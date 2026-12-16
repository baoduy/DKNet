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
    [InlineData(KnownStatusResult.Created, 201, "{\"id\":1}")]
    [InlineData(KnownStatusResult.CreatedInNestedUnion, 201, "{\"id\":1}")]
    [InlineData(KnownStatusResult.EmptyInUnion, 200, null)]
    [InlineData(KnownStatusResult.JsonWithNullStatus, 200, "{\"id\":1}")]
    [InlineData(KnownStatusResult.Empty, 200, null)]
    [InlineData(KnownStatusResult.NoContent, 204, null)]
    [InlineData(KnownStatusResult.OkWithoutValue, 200, null)]
    [InlineData(KnownStatusResult.OkWithNullValue, 200, null)]
    // Text/Content results keep their pre-DRK-2637 cached body (the serialized result); left open for a follow-up.
    [InlineData(KnownStatusResult.Text, 200, "{\"responseContent\":\"hello\",\"contentType\":null,\"statusCode\":null}")]
    [InlineData(KnownStatusResult.PlainDto, 200, "{\"id\":1}")]
    [InlineData(KnownStatusResult.Null, 200, "null")]
    public async Task InvokeAsync_WhenResultStatusIsKnownBeforeExecution_MarksKeyAsProcessedWithThatStatusAndBody(
        KnownStatusResult handlerResult,
        int expectedStatusCode,
        string? expectedBody)
    {
        // Arrange - a value-less IResult is stored with a null body (D8); a value is serialized as before.
        var store = new MarkRecordingStore();
        var filter = new IdempotencyEndpointFilter(
            store,
            Options.Create(new IdempotencyOptions()),
            NullLogger<IdempotencyEndpointFilter>.Instance);
        object? result = handlerResult switch
        {
            KnownStatusResult.Created => TypedResults.Created("/api/orders/1", new { id = 1 }),
            KnownStatusResult.CreatedInNestedUnion =>
                (Results<Results<Created<OrderDto>, NotFound>, BadRequest>)
                (Results<Created<OrderDto>, NotFound>)TypedResults.Created("/api/orders/1", new OrderDto(1)),
            KnownStatusResult.EmptyInUnion => (Results<EmptyHttpResult, NotFound>)EmptyHttpResult.Instance,
            KnownStatusResult.JsonWithNullStatus => TypedResults.Json(new { id = 1 }),
            KnownStatusResult.Empty => EmptyHttpResult.Instance,
            KnownStatusResult.NoContent => TypedResults.NoContent(),
            KnownStatusResult.OkWithoutValue => TypedResults.Ok(),
            KnownStatusResult.OkWithNullValue => TypedResults.Ok<OrderDto?>(null),
            KnownStatusResult.Text => TypedResults.Text("hello"),
            KnownStatusResult.PlainDto => new { id = 1 },
            KnownStatusResult.Null => null,
            _ => throw new ArgumentOutOfRangeException(nameof(handlerResult), handlerResult, null)
        };

        // Act
        await filter.InvokeAsync(
            CreateContext(),
            _ => ValueTask.FromResult(result));

        // Assert
        store.Marked.ShouldBe([(expectedStatusCode, expectedBody)]);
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
        store.Marked.ShouldBeEmpty();
    }

    private static EndpointFilterInvocationContext CreateContext()
    {
        var httpContext = new DefaultHttpContext { Request = { Method = "POST", Path = "/api/orders" } };
        httpContext.Request.Headers["X-Idempotency-Key"] = "order-42";
        return EndpointFilterInvocationContext.Create(httpContext);
    }

    #endregion

    #region Nested Types

    public enum KnownStatusResult
    {
        Created,
        CreatedInNestedUnion,
        EmptyInUnion,
        JsonWithNullStatus,
        Empty,
        NoContent,
        OkWithoutValue,
        OkWithNullValue,
        Text,
        PlainDto,
        Null
    }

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
        public List<(int StatusCode, string? Body)> Marked { get; } = [];

        public ValueTask<(bool processed, CachedResponse? response)> IsKeyProcessedAsync(IdempotentKeyInfo keyInfo) =>
            ValueTask.FromResult<(bool, CachedResponse?)>((false, null));

        public ValueTask MarkKeyAsProcessedAsync(IdempotentKeyInfo keyInfo, CachedResponse cachedResponse)
        {
            Marked.Add((cachedResponse.StatusCode, cachedResponse.Body));
            return ValueTask.CompletedTask;
        }
    }

    #endregion
}
