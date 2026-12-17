// <copyright file="FilterTestDoubles.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Security.Claims;
using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace AspCore.Idempotency.Tests.Fixtures;

/// <summary>
///     Shared harness for tests that drive <see cref="IdempotencyEndpointFilter" /> directly, without a web host.
/// </summary>
internal static class FilterHarness
{
    #region Methods

    public static ClaimsPrincipal AuthenticatedUser(string userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "TestAuth"));

    public static EndpointFilterInvocationContext CreateContext(string idempotencyKey, ClaimsPrincipal? user = null)
    {
        var httpContext = new DefaultHttpContext
        {
            Request = { Method = "POST", Path = "/api/orders" }
        };
        httpContext.Request.Headers["X-Idempotency-Key"] = idempotencyKey;
        if (user is not null) httpContext.User = user;

        return EndpointFilterInvocationContext.Create(httpContext);
    }

    public static IdempotencyEndpointFilter CreateFilter(
        IIdempotencyKeyStore store,
        IdempotencyOptions? options = null,
        ILogger<IdempotencyEndpointFilter>? logger = null) =>
        new(store, Options.Create(options ?? new IdempotencyOptions()), logger ?? new CapturingLogger());

    #endregion
}

/// <summary>
///     Hand-written <see cref="IIdempotencyKeyStore" /> fake: returns a configured reservation outcome and
///     records every call the filter makes, so a test can assert what the filter asked the store to do.
/// </summary>
internal sealed class FakeIdempotencyKeyStore : IIdempotencyKeyStore
{
    #region Properties

    public int MarkCalls { get; private set; }

    public (bool processed, CachedResponse? response) ProcessedResult { get; set; } = (false, null);

    public int ReleaseCalls { get; private set; }

    /// <summary>When set, <see cref="ReleaseKeyAsync" /> throws this exception after recording the call.</summary>
    public Exception? ReleaseException { get; set; }

    public bool ThrowOnMarkProcessed { get; set; }

    #endregion

    #region Methods

    public ValueTask<(bool processed, CachedResponse? response)> IsKeyProcessedAsync(IdempotentKeyInfo keyInfo) =>
        ValueTask.FromResult(ProcessedResult);

    public ValueTask MarkKeyAsProcessedAsync(IdempotentKeyInfo keyInfo, CachedResponse cachedResponse)
    {
        MarkCalls++;
        if (ThrowOnMarkProcessed) throw new InvalidOperationException("store unavailable");
        return ValueTask.CompletedTask;
    }

    public ValueTask ReleaseKeyAsync(IdempotentKeyInfo keyInfo)
    {
        ReleaseCalls++;
        if (ReleaseException is not null) throw ReleaseException;
        return ValueTask.CompletedTask;
    }

    #endregion
}

/// <summary>
///     Captures every log entry the filter writes, with its level, rendered message and exception.
/// </summary>
internal sealed class CapturingLogger : ILogger<IdempotencyEndpointFilter>
{
    #region Fields

    private readonly List<(LogLevel Level, string Message, Exception? Exception)> _messages = [];

    #endregion

    #region Properties

    public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Messages => _messages;

    #endregion

    #region Methods

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        _messages.Add((logLevel, formatter(state, exception), exception));

    #endregion
}
