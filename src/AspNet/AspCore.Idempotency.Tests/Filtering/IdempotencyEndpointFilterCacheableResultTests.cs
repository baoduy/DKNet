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
    [InlineData("Results union nested in a Results union, Created arm", 201)]
    [InlineData("Results union, EmptyHttpResult arm", 200)]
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
        object? result = handlerResult switch
        {
            "TypedResults.Created" => TypedResults.Created("/api/orders/1", new { id = 1 }),
            "Results union nested in a Results union, Created arm" =>
                (Results<Results<Created<OrderDto>, NotFound>, BadRequest>)
                (Results<Created<OrderDto>, NotFound>)TypedResults.Created("/api/orders/1", new OrderDto(1)),
            "Results union, EmptyHttpResult arm" => (Results<EmptyHttpResult, NotFound>)EmptyHttpResult.Instance,
            "TypedResults.Json (null status)" => TypedResults.Json(new { id = 1 }),
            "EmptyHttpResult (void handler)" => EmptyHttpResult.Instance,
            "plain DTO" => new { id = 1 },
            _ => null
        };

        // Act
        await filter.InvokeAsync(
            CreateContext(),
            _ => ValueTask.FromResult(result));

        // Assert
        store.MarkedStatusCodes.ShouldBe([expectedStatusCode]);
    }

    [Fact]
    public async Task InvokeAsync_WhenUnionSuccessArmIsRetried_ReplaysInnerCreatedBodyWith201()
    {
        // Arrange - D7 success arm: the union is unwrapped, so the inner Created<T> decides status and body.
        var options = Options.Create(new IdempotencyOptions { ConflictHandling = IdempotentConflictHandling.CachedResult });
        var filter = new IdempotencyEndpointFilter(
            new IdempotencyInMemoryStore(options, NullLogger<IdempotencyInMemoryStore>.Instance),
            options,
            NullLogger<IdempotencyEndpointFilter>.Instance);
        var handlerCalls = 0;
        EndpointFilterDelegate next = _ =>
        {
            handlerCalls++;
            Results<Created<OrderDto>, NotFound> union = TypedResults.Created("/api/orders/1", new OrderDto(1));
            return ValueTask.FromResult<object?>(union);
        };

        // Act
        await filter.InvokeAsync(CreateContext(), next);
        var replay = await filter.InvokeAsync(CreateContext(), next);

        // Assert
        handlerCalls.ShouldBe(1);
        var content = replay.ShouldBeOfType<ContentHttpResult>();
        content.StatusCode.ShouldBe(StatusCodes.Status201Created);
        content.ResponseContent.ShouldBe("{\"id\":1}");
    }

    [Theory]
    [InlineData("Results<Created, NotFound> NotFound arm")]
    [InlineData("Results<Created, deferred IResult> deferred arm")]
    public async Task InvokeAsync_WhenUnionFailureArmIsReturned_DoesNotMarkKeyAsProcessed(string handlerResult)
    {
        // Arrange - D7 failure arms: a 404 arm is outside the cacheable range, a deferred arm has no known status.
        var store = new MarkRecordingStore();
        var filter = new IdempotencyEndpointFilter(
            store,
            Options.Create(new IdempotencyOptions()),
            NullLogger<IdempotencyEndpointFilter>.Instance);
        object result = handlerResult.Contains("NotFound arm", StringComparison.Ordinal)
            ? (Results<Created<OrderDto>, NotFound>)TypedResults.NotFound()
            : (Results<Created<OrderDto>, DeferredFailureResult>)new DeferredFailureResult();

        // Act
        var returned = await filter.InvokeAsync(CreateContext(), _ => ValueTask.FromResult<object?>(result));

        // Assert
        returned.ShouldBeSameAs(result);
        store.MarkedStatusCodes.ShouldBeEmpty();
    }

    private static EndpointFilterInvocationContext CreateContext()
    {
        var httpContext = new DefaultHttpContext { Request = { Method = "POST", Path = "/api/orders" } };
        httpContext.Request.Headers["X-Idempotency-Key"] = "order-42";
        return EndpointFilterInvocationContext.Create(httpContext);
    }

    #endregion

    #region Nested Types

    public sealed record OrderDto(int Id);

    /// <summary>An <see cref="IResult" /> that only sets its status when executed.</summary>
    public sealed class DeferredFailureResult : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        }
    }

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
