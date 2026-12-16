// <copyright file="IdempotencyEndpointFilterValuelessReplayTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Collections.Concurrent;
using System.Net;
using DKNet.AspCore.Extensions.Responses;
using DKNet.AspCore.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2637 review finding 1 (D8): under <see cref="IdempotentConflictHandling.CachedResult" />, a replay of a
///     result that carries no value has the original status and no body. Runs on a real Kestrel host, because
///     TestServer does not enforce "no body on 204" the way Kestrel does.
/// </summary>
public sealed class IdempotencyEndpointFilterValuelessReplayTests : IAsyncLifetime
{
    #region Fields

    private readonly ConcurrentDictionary<string, int> _handlerCalls = new();
    private WebApplication? _app;
    private HttpClient? _client;

    #endregion

    #region Methods

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddIdempotentKey(o => o.ConflictHandling = IdempotentConflictHandling.CachedResult);
        _app = builder.Build();

        _app.MapPost("/no-content", () => Handled("/no-content", TypedResults.NoContent())).RequiredIdempotentKey();
        _app.MapPost("/union-no-content", Results<NoContent, NotFound> () =>
            Handled("/union-no-content", TypedResults.NoContent())).RequiredIdempotentKey();
        _app.MapPost("/ok-empty", () => Handled("/ok-empty", TypedResults.Ok())).RequiredIdempotentKey();
        _app.MapPost("/result-ok", () => Handled("/result-ok", FluentResults.Result.Ok().Response()))
            .RequiredIdempotentKey();
        _app.MapPost("/void", () => { Handled("/void", 0); }).RequiredIdempotentKey();
        _app.MapPost("/created", () => Handled("/created", TypedResults.Created("/created/1", new { id = 1 })))
            .RequiredIdempotentKey();

        await _app.StartAsync(TestContext.Current.CancellationToken);
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("/no-content", HttpStatusCode.NoContent)]
    [InlineData("/union-no-content", HttpStatusCode.NoContent)]
    [InlineData("/ok-empty", HttpStatusCode.OK)]
    [InlineData("/result-ok", HttpStatusCode.OK)]
    [InlineData("/void", HttpStatusCode.OK)]
    public async Task InvokeAsync_WhenValuelessResultIsReplayed_ReturnsOriginalStatusWithNoBody(
        string route,
        HttpStatusCode expectedStatus)
    {
        // Arrange
        var key = Guid.NewGuid().ToString();

        // Act
        using var first = await PostAsync(route, key);
        using var replay = await PostAsync(route, key);

        // Assert
        first.StatusCode.ShouldBe(expectedStatus);
        _handlerCalls[route].ShouldBe(1);
        replay.StatusCode.ShouldBe(expectedStatus);
        (await replay.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(string.Empty);
        replay.Content.Headers.ContentType.ShouldBeNull();
    }

    [Fact]
    public async Task InvokeAsync_WhenCreatedWithBodyIsReplayed_ReturnsOriginalStatusAndBody()
    {
        // Arrange
        var key = Guid.NewGuid().ToString();

        // Act
        using var first = await PostAsync("/created", key);
        using var replay = await PostAsync("/created", key);

        // Assert
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        _handlerCalls["/created"].ShouldBe(1);
        replay.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await replay.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("{\"id\":1}");
    }

    private T Handled<T>(string route, T result)
    {
        _handlerCalls.AddOrUpdate(route, 1, (_, calls) => calls + 1);
        return result;
    }

    private Task<HttpResponseMessage> PostAsync(string route, string key) =>
        _client!.SendAsync(
            new HttpRequestMessage(HttpMethod.Post, route) { Headers = { { "X-Idempotency-Key", key } } },
            TestContext.Current.CancellationToken);

    #endregion
}
