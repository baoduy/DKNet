// <copyright file="IdempotencyRedisStoreConcurrencyTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;

namespace AspCore.Idempotency.RedisStore.Tests.Unit;

/// <summary>
///     Proves the atomicity contract that is the point of DRK-329: N truly concurrent callers for the same key
///     must yield exactly one reservation winner. Backs the mocked <see cref="IDatabase" />'s <c>SET NX GET</c>
///     behaviour (<c>StringSetAndGetAsync</c>) with a real
///     <see cref="ConcurrentDictionary{TKey,TValue}" />, whose <c>TryAdd</c> gives the same "only one caller wins"
///     guarantee as Redis's atomic <c>SET NX GET</c> - so the reservation race is genuinely exercised rather than
///     asserted from a canned mock sequence. No live Redis is involved.
/// </summary>
public sealed class IdempotencyRedisStoreConcurrencyTests
{
    #region Methods

    private static IdempotencyRedisStore CreateStore(
        ConcurrentDictionary<string, string>? backingStore = null,
        Mock<IDatabase>? database = null)
    {
        backingStore ??= new ConcurrentDictionary<string, string>();
        database ??= new Mock<IDatabase>();

        // Mirrors "SET key value NX GET": TryAdd is the atomic single-winner op; a caller that loses reads
        // back whatever the winner stored, in one round trip - exactly what StringSetAndGetAsync gives.
        database.Setup(d => d.StringSetAndGetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(), It.IsAny<bool>(),
                When.NotExists, It.IsAny<CommandFlags>()))
            .ReturnsAsync((RedisKey key, RedisValue value, TimeSpan? _, bool _, When _, CommandFlags _) =>
                backingStore.TryAdd(key!, value!)
                    ? RedisValue.Null
                    : backingStore.TryGetValue(key!, out var existing) ? (RedisValue)existing : RedisValue.Null);

        database.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync((RedisKey key, CommandFlags flags) => backingStore.TryRemove(key!, out var removed));

        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database.Object);

        return new IdempotencyRedisStore(
            multiplexer.Object,
            Options.Create(new IdempotencyOptions()),
            NullLogger<IdempotencyRedisStore>.Instance);
    }

    [Fact]
    public async Task IsKeyProcessedAsync_ConcurrentRequestsWithSameKey_OnlyOneReservationWins()
    {
        // Arrange
        var store = CreateStore();
        var keyInfo = new IdempotentKeyInfo
        {
            Endpoint = "/api/items",
            Method = "POST",
            IdempotentKey = Guid.NewGuid().ToString()
        };

        // Act - fire 10 genuinely concurrent reservation attempts for the identical composite key.
        var tasks = Enumerable.Range(0, 10)
            .Select(_ => store.IsKeyProcessedAsync(keyInfo).AsTask())
            .ToArray();
        var results = await Task.WhenAll(tasks);

        // Assert - exactly one caller wins the reservation (false, null); every other concurrent caller
        // observes the in-flight collision path.
        results.Count(r => !r.processed).ShouldBe(1);
        results.Count(r => r.processed).ShouldBe(9);
    }

    [Fact]
    public async Task IsKeyProcessedAsync_ConcurrentRequestsAgainstExpiredEntry_NeverDeletesAndAtMostOneWins()
    {
        // Arrange - Redis still holds a completed response whose payload ExpiresAt has passed (TTL not fired
        // yet, e.g. clock skew). No caller may delete it: a blind delete could remove a concurrent caller's fresh
        // reservation and let two callers both win.
        var options = new IdempotencyOptions();
        var keyInfo = new IdempotentKeyInfo
        {
            Endpoint = "/api/items",
            Method = "POST",
            IdempotentKey = Guid.NewGuid().ToString()
        };
        var cacheKey = options.CachePrefix +
                       Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(keyInfo.CompositeKey)));
        var expiredJson = JsonSerializer.Serialize(
            new CachedResponse
            {
                StatusCode = 200,
                Body = "{\"id\":1}",
                ContentType = "application/json",
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-2),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(-1)
            },
            options.JsonSerializerOptions);
        var backingStore = new ConcurrentDictionary<string, string>();
        backingStore[cacheKey] = expiredJson;
        var database = new Mock<IDatabase>();
        var store = CreateStore(backingStore, database);

        // Act - fire 10 genuinely concurrent reservation attempts against the stale-but-present entry.
        var tasks = Enumerable.Range(0, 10)
            .Select(_ => store.IsKeyProcessedAsync(keyInfo).AsTask())
            .ToArray();
        var results = await Task.WhenAll(tasks);

        // Assert - never deleted, the stale entry is still the only stored value (a single key proves the seed hit
        // the store's real cache key), and at most one caller wins
        // (with this non-evicting fake: none).
        database.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Never);
        backingStore.Count.ShouldBe(1);
        backingStore[cacheKey].ShouldBe(expiredJson);
        results.Count(r => !r.processed).ShouldBeLessThanOrEqualTo(1);
    }

    #endregion
}
