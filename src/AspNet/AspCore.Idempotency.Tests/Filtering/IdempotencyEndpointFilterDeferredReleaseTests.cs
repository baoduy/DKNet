// <copyright file="IdempotencyEndpointFilterDeferredReleaseTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Net;
using AspCore.Idempotency.Tests.Fixtures;
using DKNet.AspCore.Extensions.Responses;
using DKNet.AspCore.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using static AspCore.Idempotency.Tests.Fixtures.FilterHarness;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2637 D11 (rule R6): a result whose status is decided when it executes is never cached, but once it has
///     executed with a status of 400 or more its reservation is released before the response is sent, so an
///     immediate same-key retry runs the handler again. Below 400 the reservation is kept.
/// </summary>
public sealed class IdempotencyEndpointFilterDeferredReleaseTests : IAsyncLifetime
{
    #region Fields

    private KestrelIdempotencyHost? _host;

    #endregion

    #region Methods

    public async ValueTask InitializeAsync() =>
        _host = await KestrelIdempotencyHost.StartAsync(IdempotentConflictHandling.ConflictResponse, (host, app) =>
        {
            app.MapPost("/fail", () => host.Handled("/fail", FluentResults.Result.Fail("rejected").Response()))
                .RequiredIdempotentKey();
            app.MapPost("/deferred-accepted", () =>
                    host.Handled("/deferred-accepted", new DeferredStatusResult(StatusCodes.Status202Accepted)))
                .RequiredIdempotentKey();
        });

    public async ValueTask DisposeAsync()
    {
        if (_host is not null) await _host.DisposeAsync();
    }

    [Fact]
    public async Task InvokeAsync_WhenFailedResponseIsRetriedImmediately_ReachesHandlerAgain()
    {
        // Arrange
        var key = Guid.NewGuid().ToString();

        // Act - no wait for the reservation to expire
        using var first = await _host!.PostAsync("/fail", key);
        using var retry = await _host.PostAsync("/fail", key);

        // Assert
        first.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        retry.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _host.HandlerCalls["/fail"].ShouldBe(2);
    }

    [Fact]
    public async Task InvokeAsync_WhenDeferredResultSucceedsBelow400_KeepsReservationAndRetryGets409()
    {
        // Arrange
        var key = Guid.NewGuid().ToString();

        // Act
        using var first = await _host!.PostAsync("/deferred-accepted", key);
        using var retry = await _host.PostAsync("/deferred-accepted", key);

        // Assert
        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        retry.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        _host.HandlerCalls["/deferred-accepted"].ShouldBe(1);
    }

    [Theory]
    [InlineData(400, 1)]
    [InlineData(399, 0)]
    public async Task InvokeAsync_WhenDeferredResultStarts_ReleasesOnlyAt400OrAbove(int executedStatus, int releases)
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore();
        var (context, starting) = CreateContextCapturingOnStarting();

        // Act
        await CreateFilter(store).InvokeAsync(
            context,
            _ => ValueTask.FromResult<object?>(new DeferredStatusResult(executedStatus)));
        context.HttpContext.Response.StatusCode = executedStatus;
        await starting.FireAsync();

        // Assert
        store.ReleaseCalls.ShouldBe(releases);
        store.MarkCalls.ShouldBe(0);
    }

    [Fact]
    public async Task InvokeAsync_WhenReleaseThrowsAsResponseStarts_LogsWarningAndLetsResponseGoOut()
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore { ReleaseException = new InvalidOperationException("store down") };
        var logger = new CapturingLogger();
        var (context, starting) = CreateContextCapturingOnStarting();

        // Act
        await CreateFilter(store, logger: logger).InvokeAsync(
            context,
            _ => ValueTask.FromResult<object?>(FluentResults.Result.Fail("rejected").Response()));
        context.HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        var fire = () => starting.FireAsync();

        // Assert
        await fire.ShouldNotThrowAsync();
        store.ReleaseCalls.ShouldBe(1);
        logger.Messages.ShouldContain(m => m.Level == LogLevel.Warning && m.Exception == store.ReleaseException);
    }

    private static (EndpointFilterInvocationContext Context, StartingCallbacks Starting) CreateContextCapturingOnStarting()
    {
        var context = CreateContext(Guid.NewGuid().ToString());
        var starting = new StartingCallbacks();
        context.HttpContext.Features.Set<IHttpResponseFeature>(starting);
        return (context, starting);
    }

    #endregion

    #region Nested Types

    /// <summary>An <see cref="IResult" /> that only sets its status when executed.</summary>
    private sealed class DeferredStatusResult(int statusCode) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = statusCode;
            return Task.CompletedTask;
        }
    }

    /// <summary>Records <c>OnStarting</c> callbacks so a test can run them as the server would.</summary>
    private sealed class StartingCallbacks : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _callbacks = [];

        public override void OnStarting(Func<object, Task> callback, object state) => _callbacks.Add((callback, state));

        public async Task FireAsync()
        {
            foreach (var (callback, state) in _callbacks) await callback(state);
        }
    }

    #endregion
}
