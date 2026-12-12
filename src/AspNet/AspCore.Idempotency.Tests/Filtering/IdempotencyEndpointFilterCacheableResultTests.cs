// <copyright file="IdempotencyEndpointFilterCacheableResultTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2637 guard: only an <see cref="IResult" /> that decides its status when it executes is skipped.
///     Results whose status the filter can read before execution, and non-<see cref="IResult" /> values,
///     are still cached with the status they had before the fix.
/// </summary>
public class IdempotencyEndpointFilterCacheableResultTests
{
    #region Methods

    [Theory]
    [InlineData("TypedResults.Created", 201)]
    [InlineData("TypedResults.Json (null status)", 200)]
    [InlineData("EmptyHttpResult (void handler)", 200)]
    [InlineData("plain DTO", 200)]
    [InlineData("null", 200)]
    public async Task InvokeAsync_WhenResultStatusIsKnownBeforeExecution_MarksKeyAsProcessedWithThatStatus(
        string handlerResult,
        int expectedStatusCode)
    {
        // Arrange
        var store = new MarkRecordingStore();
        var filter = new IdempotencyEndpointFilter(
            store,
            Options.Create(new IdempotencyOptions()),
            NullLogger<IdempotencyEndpointFilter>.Instance);
        var httpContext = new DefaultHttpContext { Request = { Method = "POST", Path = "/api/orders" } };
        httpContext.Request.Headers["X-Idempotency-Key"] = "order-42";
        object? result = handlerResult switch
        {
            "TypedResults.Created" => TypedResults.Created("/api/orders/1", new { id = 1 }),
            "TypedResults.Json (null status)" => TypedResults.Json(new { id = 1 }),
            "EmptyHttpResult (void handler)" => EmptyHttpResult.Instance,
            "plain DTO" => new { id = 1 },
            _ => null
        };

        // Act
        await filter.InvokeAsync(
            EndpointFilterInvocationContext.Create(httpContext),
            _ => ValueTask.FromResult(result));

        // Assert
        store.MarkedStatusCodes.ShouldBe([expectedStatusCode]);
    }

    #endregion

    #region Nested Types

    private sealed class MarkRecordingStore : IIdempotencyKeyStore
    {
        public List<int> MarkedStatusCodes { get; } = [];

        public ValueTask<(bool processed, CachedResponse? response)> IsKeyProcessedAsync(IdempotentKeyInfo keyInfo) =>
            ValueTask.FromResult<(bool, CachedResponse?)>((false, null));

        public ValueTask MarkKeyAsProcessedAsync(IdempotentKeyInfo keyInfo, CachedResponse cachedResponse)
        {
            MarkedStatusCodes.Add(cachedResponse.StatusCode);
            return ValueTask.CompletedTask;
        }
    }

    #endregion
}
