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
    public async Task MarkKeyAsProcessedAsync_WithNullBody_ReadsBackNullBody()
    {
        var store = fixture.Services.GetRequiredService<IIdempotencyKeyStore>();
        var keyInfo = new IdempotentKeyInfo { Endpoint = "/API/ITEMS", Method = "POST", IdempotentKey = Guid.NewGuid().ToString("N") };
        var now = DateTimeOffset.UtcNow;

        await store.IsKeyProcessedAsync(keyInfo);
        await store.MarkKeyAsProcessedAsync(keyInfo,
            new CachedResponse { StatusCode = 204, Body = null, ContentType = "", CreatedAt = now, ExpiresAt = now.AddMinutes(5) });
        var (processed, response) = await store.IsKeyProcessedAsync(keyInfo);

        processed.ShouldBeTrue();
        response!.StatusCode.ShouldBe(204);
        response.Body.ShouldBeNull();
    }
}
