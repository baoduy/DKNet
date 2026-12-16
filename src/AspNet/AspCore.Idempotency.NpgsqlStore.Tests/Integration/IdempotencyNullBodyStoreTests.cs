// <copyright file="IdempotencyNullBodyStoreTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using AspCore.Idempotency.NpgsqlStore.Tests.Fixtures;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.Extensions.DependencyInjection;

namespace AspCore.Idempotency.NpgsqlStore.Tests.Integration;

/// <summary>DRK-2637 D9: a value-less response is stored with a null body and read back as null, not "".</summary>
[Collection("Api Collection")]
public sealed class IdempotencyNullBodyStoreTests(ApiFixture fixture)
{
    [Fact]
    public async Task MarkKeyAsProcessedAsync_OkWithoutValue_ReadsBackNullBody()
    {
        // Arrange - Ok() with no value: status 200, stored without a body
        var keyInfo = new IdempotentKeyInfo { Method = "PUT", Endpoint = "/API/ORDERS/{ID}", IdempotentKey = Guid.NewGuid().ToString() };
        var store = fixture.Services.GetRequiredService<IIdempotencyKeyStore>();
        var reserved = await store.IsKeyProcessedAsync(keyInfo);

        // Act
        await store.MarkKeyAsProcessedAsync(keyInfo, new CachedResponse
        {
            StatusCode = 200, Body = null, ContentType = "application/json",
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        var replayed = await store.IsKeyProcessedAsync(keyInfo);

        // Assert
        reserved.processed.ShouldBeFalse();
        replayed.response.ShouldNotBeNull();
        replayed.response.Body.ShouldBeNull();
        replayed.response.StatusCode.ShouldBe(200);
    }
}
