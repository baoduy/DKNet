// <copyright file="IdempotencyEndpointFilterDeferredResultTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.AspCore.Extensions.Responses;
using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2637 (IDEM-CACHE-001): an <see cref="IResult" /> whose status is decided only when it executes
///     (the <c>ErrorResponseResult</c> that <c>Result.Fail(..).Response()</c> returns) runs after every endpoint
///     filter has returned, so the filter cannot know its status and must not record the key as processed.
/// </summary>
public class IdempotencyEndpointFilterDeferredResultTests
{
    #region Fields

    private const string Key = "order-42";

    private static readonly TimeSpan ReservationTimeout = TimeSpan.FromMilliseconds(20);

    #endregion

    #region Methods

    [Theory]
    [InlineData(DeferredFailure.ResultResponse)]
    [InlineData(DeferredFailure.TypedResultResponse)]
    [InlineData(DeferredFailure.TestLocalDeferredResult)]
    public async Task InvokeAsync_WhenHandlerReturnsDeferredFailure_DoesNotMarkKeyAsProcessed(DeferredFailure kind)
    {
        // Arrange
        var (filter, store) = CreateFilter(IdempotentConflictHandling.ConflictResponse);
        var failure = CreateFailure(kind);

        // Act
        var result = await filter.InvokeAsync(CreateContext(), _ => ValueTask.FromResult<object?>(failure));

        // Assert
        result.ShouldBeSameAs(failure);
        store.MarkedResponses.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData(IdempotentConflictHandling.ConflictResponse)]
    [InlineData(IdempotentConflictHandling.CachedResult)]
    public async Task InvokeAsync_WhenFailedResponseRetriedAfterReservationExpires_HandlerRunsAgain(
        IdempotentConflictHandling conflictHandling)
    {
        // Arrange
        var (filter, _) = CreateFilter(conflictHandling);
        var failure = FluentResults.Result.Fail("business rule rejected").Response();
        var handlerCalls = 0;
        EndpointFilterDelegate next = _ =>
        {
            handlerCalls++;
            return ValueTask.FromResult<object?>(failure);
        };

        // Act
        await filter.InvokeAsync(CreateContext(), next);
        await Task.Delay(ReservationTimeout * 5, TestContext.Current.CancellationToken);
        var retry = await filter.InvokeAsync(CreateContext(), next);

        // Assert
        handlerCalls.ShouldBe(2);
        retry.ShouldBeSameAs(failure);
    }

    private static EndpointFilterInvocationContext CreateContext()
    {
        var httpContext = new DefaultHttpContext { Request = { Method = "POST", Path = "/api/orders" } };
        httpContext.Request.Headers["X-Idempotency-Key"] = Key;
        return EndpointFilterInvocationContext.Create(httpContext);
    }

    private static IResult CreateFailure(DeferredFailure kind) => kind switch
    {
        DeferredFailure.ResultResponse => FluentResults.Result.Fail("business rule rejected").Response(),
        DeferredFailure.TypedResultResponse => FluentResults.Result.Fail<int>("business rule rejected").Response(),
        _ => new DeferredBadRequestResult()
    };

    private static (IdempotencyEndpointFilter Filter, RecordingStore Store) CreateFilter(
        IdempotentConflictHandling conflictHandling)
    {
        var options = Options.Create(new IdempotencyOptions
        {
            ConflictHandling = conflictHandling,
            InFlightReservationTimeout = ReservationTimeout
        });
        var store = new RecordingStore(
            new IdempotencyInMemoryStore(options, NullLogger<IdempotencyInMemoryStore>.Instance));
        return (new IdempotencyEndpointFilter(store, options, NullLogger<IdempotencyEndpointFilter>.Instance), store);
    }

    #endregion

    #region Nested Types

    public enum DeferredFailure
    {
        ResultResponse,
        TypedResultResponse,
        TestLocalDeferredResult
    }

    /// <summary>An <see cref="IResult" /> that only sets its status when executed, like <c>ErrorResponseResult</c>.</summary>
    private sealed class DeferredBadRequestResult : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        }
    }

    /// <summary>Records every <see cref="MarkKeyAsProcessedAsync" /> call, then delegates to the real store.</summary>
    private sealed class RecordingStore(IIdempotencyKeyStore inner) : IIdempotencyKeyStore
    {
        public List<CachedResponse> MarkedResponses { get; } = [];

        public ValueTask<(bool processed, CachedResponse? response)> IsKeyProcessedAsync(IdempotentKeyInfo keyInfo) =>
            inner.IsKeyProcessedAsync(keyInfo);

        public ValueTask MarkKeyAsProcessedAsync(IdempotentKeyInfo keyInfo, CachedResponse cachedResponse)
        {
            MarkedResponses.Add(cachedResponse);
            return inner.MarkKeyAsProcessedAsync(keyInfo, cachedResponse);
        }
    }

    #endregion
}
