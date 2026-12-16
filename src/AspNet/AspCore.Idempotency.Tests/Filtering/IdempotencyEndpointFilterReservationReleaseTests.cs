// <copyright file="IdempotencyEndpointFilterReservationReleaseTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using AspCore.Idempotency.Tests.Fixtures;
using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static AspCore.Idempotency.Tests.Fixtures.FilterHarness;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2642 acceptance tests: a request that throws or ends in a status of 400 or above releases its
///     in-flight reservation, so a same-key retry reaches the handler at once instead of getting 409 until
///     <see cref="IdempotencyOptions.InFlightReservationTimeout" /> expires. A result that is not cached with a
///     status below 400, or a cacheable result whose cache write fails, keeps the reservation (R3, R4).
/// </summary>
public sealed class IdempotencyEndpointFilterReservationReleaseTests
{
    #region Fields

    private const string Key = "order-42";

    #endregion

    #region Methods

    private static IdempotencyInMemoryStore CreateInMemoryStore(IdempotencyOptions options) =>
        new(Options.Create(options), NullLogger<IdempotencyInMemoryStore>.Instance);

    private static IResult FailureResult(int statusCode) => statusCode switch
    {
        400 => TypedResults.BadRequest(),
        404 => TypedResults.NotFound(),
        _ => TypedResults.StatusCode(statusCode)
    };

    // D1 / R1
    [Fact]
    public async Task InvokeAsync_WhenHandlerThrowsThenSucceeds_RethrowsOriginalExceptionAndRetryReachesHandler()
    {
        // Arrange - real in-memory store, so the reservation the first call takes is the one the retry meets.
        var options = new IdempotencyOptions();
        var filter = CreateFilter(CreateInMemoryStore(options), options);
        var handlerCalls = 0;
        var failure = new InvalidOperationException("handler failed");
        EndpointFilterDelegate next = _ =>
        {
            handlerCalls++;
            if (handlerCalls == 1) throw failure;
            return ValueTask.FromResult<object?>(TypedResults.Ok("done"));
        };

        // Act
        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => filter.InvokeAsync(CreateContext(Key), next).AsTask());
        var retry = await filter.InvokeAsync(CreateContext(Key), next);

        // Assert
        thrown.ShouldBeSameAs(failure);
        handlerCalls.ShouldBe(2);
        retry.ShouldBeOfType<Ok<string>>().Value.ShouldBe("done");
    }

    // D2 (400), D3 (404, 500) / R2
    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task InvokeAsync_WhenHandlerReturnsFailureStatusThenRetries_RetryReachesHandler(int statusCode)
    {
        // Arrange
        var options = new IdempotencyOptions();
        var filter = CreateFilter(CreateInMemoryStore(options), options);
        var failure = FailureResult(statusCode);
        var handlerCalls = 0;
        EndpointFilterDelegate next = _ =>
        {
            handlerCalls++;
            return ValueTask.FromResult<object?>(handlerCalls == 1 ? failure : TypedResults.Ok("done"));
        };

        // Act
        var first = await filter.InvokeAsync(CreateContext(Key), next);
        var retry = await filter.InvokeAsync(CreateContext(Key), next);

        // Assert
        first.ShouldBeSameAs(failure);
        handlerCalls.ShouldBe(2);
        retry.ShouldBeOfType<Ok<string>>().Value.ShouldBe("done");
    }

    // D2, D3 at the store port / R2 - presence sibling of the D4 and R4 guards below.
    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task InvokeAsync_WhenHandlerReturnsFailureStatus_ReleasesReservationOnceWithoutCaching(int statusCode)
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore();
        var filter = CreateFilter(store);
        var failure = FailureResult(statusCode);

        // Act
        var result = await filter.InvokeAsync(
            CreateContext(Key), _ => ValueTask.FromResult<object?>(failure));

        // Assert
        result.ShouldBeSameAs(failure);
        store.ReleaseCalls.ShouldBe(1);
        store.MarkCalls.ShouldBe(0);
    }

    // D1 at the store port / R1
    [Fact]
    public async Task InvokeAsync_WhenHandlerThrows_ReleasesReservationOnceAndRethrowsOriginalException()
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore();
        var filter = CreateFilter(store);
        var failure = new InvalidOperationException("handler failed");

        // Act
        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => filter.InvokeAsync(CreateContext(Key), _ => throw failure).AsTask());

        // Assert
        thrown.ShouldBeSameAs(failure);
        store.ReleaseCalls.ShouldBe(1);
        store.MarkCalls.ShouldBe(0);
    }

    // D4 / R3 - guard: today's behaviour, the reservation is kept.
    [Theory]
    [InlineData(302, 299)]
    [InlineData(202, 201)]
    public async Task InvokeAsync_WhenUncachedStatusIsBelow400_KeepsReservation(int statusCode, int maxCacheable)
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore();
        var filter = CreateFilter(store, new IdempotencyOptions { MaxStatusCodeForCaching = maxCacheable });
        var handlerResult = TypedResults.StatusCode(statusCode);

        // Act
        var result = await filter.InvokeAsync(
            CreateContext(Key), _ => ValueTask.FromResult<object?>(handlerResult));

        // Assert
        result.ShouldBeSameAs(handlerResult);
        store.ReleaseCalls.ShouldBe(0);
        store.MarkCalls.ShouldBe(0);
    }

    // R4 (other exception) - guard: the command committed, so the reservation is kept.
    [Fact]
    public async Task InvokeAsync_WhenCacheWriteThrows_KeepsReservation()
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore { ThrowOnMarkProcessed = true };
        var filter = CreateFilter(store);

        // Act
        var result = await filter.InvokeAsync(
            CreateContext(Key), _ => ValueTask.FromResult<object?>(TypedResults.Created("/api/orders/1", "done")));

        // Assert
        result.ShouldBeOfType<Created<string>>().Value.ShouldBe("done");
        store.MarkCalls.ShouldBe(1);
        store.ReleaseCalls.ShouldBe(0);
    }

    // R4 (JsonException) - guard: the command committed, so the reservation is kept.
    [Fact]
    public async Task InvokeAsync_WhenCachedResponseCannotBeSerialized_KeepsReservation()
    {
        // Arrange - a self-referencing graph fails System.Text.Json's cycle detection.
        var store = new FakeIdempotencyKeyStore();
        var filter = CreateFilter(store);
        var cyclic = new CyclicNode();
        cyclic.Self = cyclic;

        // Act
        await filter.InvokeAsync(CreateContext(Key), _ => ValueTask.FromResult<object?>(TypedResults.Ok(cyclic)));

        // Assert
        store.MarkCalls.ShouldBe(0);
        store.ReleaseCalls.ShouldBe(0);
    }

    // D8 / R1
    [Fact]
    public async Task InvokeAsync_WhenHandlerThrowsAndReleaseThrows_RethrowsHandlerExceptionAndLogsReleaseFailure()
    {
        // Arrange - the key carries a trailing newline that passes validation, so the release-failure log
        // entry also proves it is written with the sanitized key on a single line.
        var releaseFailure = new TimeoutException("store unavailable");
        var store = new FakeIdempotencyKeyStore { ReleaseException = releaseFailure };
        var logger = new CapturingLogger();
        var filter = CreateFilter(store, logger: logger);
        var handlerFailure = new InvalidOperationException("handler failed");

        // Act
        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => filter.InvokeAsync(CreateContext("order-42\n"), _ => throw handlerFailure).AsTask());

        // Assert
        thrown.ShouldBeSameAs(handlerFailure);
        store.ReleaseCalls.ShouldBe(1);
        var entry = logger.Messages.Single(m => ReferenceEquals(m.Exception, releaseFailure));
        ((int)entry.Level).ShouldBeGreaterThanOrEqualTo((int)LogLevel.Warning);
        entry.Message.ShouldNotContain('\n');
        entry.Message.ShouldNotContain('\r');
    }

    // D9
    [Theory]
    [InlineData(IdempotentConflictHandling.CachedResult)]
    [InlineData(IdempotentConflictHandling.ConflictResponse)]
    public async Task InvokeAsync_WhenDuplicateIsStillInFlight_Returns409StillBeingProcessed(
        IdempotentConflictHandling conflictHandling)
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore { ProcessedResult = (true, null) };
        var filter = CreateFilter(store, new IdempotencyOptions { ConflictHandling = conflictHandling });
        var context = CreateContext(Key, AuthenticatedUser("user-42"));

        // Act
        var result = await filter.InvokeAsync(
            context, _ => throw new InvalidOperationException("An in-flight duplicate must not reach the handler."));

        // Assert
        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        problem.ProblemDetails.Detail.ShouldBe(
            "The request with the same idempotent key `order-42` is still being processed.");
    }

    // D10 - guard: a completed duplicate under ConflictResponse keeps today's text.
    [Fact]
    public async Task InvokeAsync_WhenCompletedDuplicateUnderConflictResponse_Returns409AlreadyProcessed()
    {
        // Arrange
        var cached = new CachedResponse
        {
            StatusCode = 201,
            Body = "\"done\"",
            ContentType = "application/json",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        var store = new FakeIdempotencyKeyStore { ProcessedResult = (true, cached) };
        var filter = CreateFilter(
            store, new IdempotencyOptions { ConflictHandling = IdempotentConflictHandling.ConflictResponse });

        // Act
        var result = await filter.InvokeAsync(
            CreateContext(Key, AuthenticatedUser("user-42")),
            _ => throw new InvalidOperationException("A duplicate must not reach the handler."));

        // Assert
        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        problem.ProblemDetails.Detail.ShouldBe(
            "The request with the same idempotent key `order-42` has already been processed.");
        store.ReleaseCalls.ShouldBe(0);
    }

    #endregion

    #region Nested Types

    private sealed class CyclicNode
    {
        public CyclicNode? Self { get; set; }
    }

    #endregion
}
