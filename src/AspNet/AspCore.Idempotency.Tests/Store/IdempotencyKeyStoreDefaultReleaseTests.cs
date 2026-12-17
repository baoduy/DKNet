// <copyright file="IdempotencyKeyStoreDefaultReleaseTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;

namespace AspCore.Idempotency.Tests.Store;

/// <summary>
///     DRK-2642: <see cref="IIdempotencyKeyStore.ReleaseKeyAsync" /> is a default interface method, so a store
///     written before it existed still compiles and keeps today's behaviour (release does nothing).
/// </summary>
public sealed class IdempotencyKeyStoreDefaultReleaseTests
{
    [Fact]
    public async Task ReleaseKeyAsync_WhenStoreDoesNotOverrideIt_CompletesWithoutTouchingTheStore()
    {
        // Arrange - a store that implements only the two members that existed before ReleaseKeyAsync.
        var legacy = new LegacyStore();
        IIdempotencyKeyStore store = legacy;
        var keyInfo = new IdempotentKeyInfo { Endpoint = "/api/orders", Method = "POST", IdempotentKey = "order-42" };

        // Act
        var release = store.ReleaseKeyAsync(keyInfo);
        await release;

        // Assert
        release.IsCompletedSuccessfully.ShouldBeTrue();
        legacy.Calls.ShouldBe(0);
    }

    private sealed class LegacyStore : IIdempotencyKeyStore
    {
        public int Calls { get; private set; }

        public ValueTask<(bool processed, CachedResponse? response)> IsKeyProcessedAsync(IdempotentKeyInfo keyInfo)
        {
            Calls++;
            return ValueTask.FromResult<(bool, CachedResponse?)>((false, null));
        }

        public ValueTask MarkKeyAsProcessedAsync(IdempotentKeyInfo keyInfo, CachedResponse cachedResponse)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }
}
