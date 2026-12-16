// <copyright file="IdempotencyRedisStoreReleaseTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;

namespace AspCore.Idempotency.RedisStore.Tests.Unit;

/// <summary>
///     DRK-2642: release edge cases not covered by <see cref="IdempotencyRedisStoreDecisionTests" />.
/// </summary>
public sealed class IdempotencyRedisStoreReleaseTests
{
    [Fact]
    public async Task ReleaseKeyAsync_WhenStoredValueIsJsonNull_OpensNoTransaction()
    {
        // Arrange - a foreign value that deserializes to null is not an in-flight reservation.
        var database = new Mock<IDatabase>();
        database.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(new RedisValue("null"));
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database.Object);
        IIdempotencyKeyStore store = new IdempotencyRedisStore(
            multiplexer.Object, Options.Create(new IdempotencyOptions()), NullLogger<IdempotencyRedisStore>.Instance);

        // Act
        await store.ReleaseKeyAsync(
            new IdempotentKeyInfo { Endpoint = "/api/orders", Method = "POST", IdempotentKey = "order-42" });

        // Assert
        database.Verify(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Once);
        database.Verify(d => d.CreateTransaction(It.IsAny<object?>()), Times.Never);
        database.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Never);
    }
}
