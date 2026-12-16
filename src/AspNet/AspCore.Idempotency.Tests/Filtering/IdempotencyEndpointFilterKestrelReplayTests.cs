// <copyright file="IdempotencyEndpointFilterKestrelReplayTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using AspCore.Idempotency.Tests.Fixtures;
using DKNet.AspCore.Extensions.Responses;
using DKNet.AspCore.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2637 D8 and D10 (rule R5): under <see cref="IdempotentConflictHandling.CachedResult" />, a replay returns
///     the original status, <c>Content-Type</c> and body. A result with no value replays with no body and no
///     <c>Content-Type</c>; Text/Content results replay their raw text. Runs on a real Kestrel host, because
///     TestServer does not enforce "no body on 204" the way Kestrel does.
/// </summary>
public sealed class IdempotencyEndpointFilterKestrelReplayTests : IAsyncLifetime
{
    #region Fields

    private const string Json = "application/json; charset=utf-8";
    private const string PlainText = "text/plain; charset=utf-8";
    private KestrelIdempotencyHost? _host;

    #endregion

    #region Methods

    public async ValueTask InitializeAsync() =>
        _host = await KestrelIdempotencyHost.StartAsync(IdempotentConflictHandling.CachedResult, Map);

    public async ValueTask DisposeAsync()
    {
        if (_host is not null) await _host.DisposeAsync();
    }

    [Theory]
    [InlineData("/ok", 200, null, "")]
    [InlineData("/ok-value", 200, Json, "{\"id\":1}")]
    [InlineData("/created", 201, null, "")]
    [InlineData("/created-value", 201, Json, "{\"id\":1}")]
    [InlineData("/accepted-value", 202, Json, "{\"id\":1}")]
    [InlineData("/no-content", 204, null, "")]
    [InlineData("/union-no-content", 204, null, "")]
    [InlineData("/result-ok", 200, null, "")]
    [InlineData("/void", 200, null, "")]
    [InlineData("/json", 200, Json, "{\"id\":1}")]
    [InlineData("/json-custom", 200, "application/vnd.x+json", "{\"id\":1}")]
    [InlineData("/text", 200, PlainText, "hello")]
    [InlineData("/content", 200, "text/html", "<p>x</p>")]
    [InlineData("/utf8-content", 200, PlainText, "hi")]
    [InlineData("/string", 200, PlainText, "hello")]
    public async Task InvokeAsync_WhenResponseIsReplayed_ReturnsOriginalStatusContentTypeAndBody(
        string route,
        int expectedStatus,
        string? expectedContentType,
        string expectedBody)
    {
        // Arrange
        var key = Guid.NewGuid().ToString();

        // Act
        using var original = await _host!.PostAsync(route, key);
        using var replay = await _host.PostAsync(route, key);

        // Assert - both responses carry the same literal status, content type and body; the handler ran once
        var originalShape = await ShapeAsync(original);
        var replayShape = await ShapeAsync(replay);
        originalShape.ShouldBe((expectedStatus, expectedContentType, expectedBody));
        replayShape.ShouldBe((expectedStatus, expectedContentType, expectedBody));
        _host.HandlerCalls[route].ShouldBe(1);
    }

    [Fact]
    public async Task InvokeAsync_WhenServerSentEventsAreRetried_NeverReplaysAnEmptySuccess()
    {
        // Arrange - D12: the event stream is not cacheable, so its reservation is kept (status below 400)
        var key = Guid.NewGuid().ToString();

        // Act
        using var original = await _host!.PostAsync("/sse", key);
        using var retry = await _host.PostAsync("/sse", key);

        // Assert
        (await ShapeAsync(original)).ShouldBe((200, "text/event-stream", "data: 1\n\ndata: 2\n\n"));
        retry.StatusCode.ShouldBe(System.Net.HttpStatusCode.Conflict);
        _host.HandlerCalls["/sse"].ShouldBe(1);
    }

    private static async Task<(int Status, string? ContentType, string Body)> ShapeAsync(HttpResponseMessage response) =>
        ((int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

    private static void Map(KestrelIdempotencyHost host, WebApplication app)
    {
        var value = new { id = 1 };
        app.MapPost("/ok", () => host.Handled("/ok", TypedResults.Ok())).RequiredIdempotentKey();
        app.MapPost("/ok-value", () => host.Handled("/ok-value", TypedResults.Ok(value))).RequiredIdempotentKey();
        app.MapPost("/created", () => host.Handled("/created", TypedResults.Created())).RequiredIdempotentKey();
        app.MapPost("/created-value", () => host.Handled("/created-value", TypedResults.Created("/x/1", value)))
            .RequiredIdempotentKey();
        app.MapPost("/accepted-value", () => host.Handled("/accepted-value", TypedResults.Accepted("/x/1", value)))
            .RequiredIdempotentKey();
        app.MapPost("/no-content", () => host.Handled("/no-content", TypedResults.NoContent())).RequiredIdempotentKey();
        app.MapPost("/union-no-content", Results<NoContent, NotFound> () =>
            host.Handled("/union-no-content", TypedResults.NoContent())).RequiredIdempotentKey();
        app.MapPost("/result-ok", () => host.Handled("/result-ok", FluentResults.Result.Ok().Response()))
            .RequiredIdempotentKey();
        app.MapPost("/void", () => { host.Handled("/void", 0); }).RequiredIdempotentKey();
        app.MapPost("/json", () => host.Handled("/json", TypedResults.Json(value))).RequiredIdempotentKey();
        app.MapPost("/json-custom", () =>
            host.Handled("/json-custom", TypedResults.Json(value, contentType: "application/vnd.x+json")))
            .RequiredIdempotentKey();
        app.MapPost("/text", () => host.Handled("/text", TypedResults.Text("hello"))).RequiredIdempotentKey();
        app.MapPost("/content", () => host.Handled("/content", TypedResults.Content("<p>x</p>", "text/html")))
            .RequiredIdempotentKey();
        app.MapPost("/utf8-content", () => host.Handled("/utf8-content", TypedResults.Text("hi"u8)))
            .RequiredIdempotentKey();
        app.MapPost("/string", () => host.Handled("/string", "hello")).RequiredIdempotentKey();
        app.MapPost("/sse", () => host.Handled("/sse", TypedResults.ServerSentEvents(Events())))
            .RequiredIdempotentKey();
    }

    private static async IAsyncEnumerable<string> Events()
    {
        yield return "1";
        await Task.Yield();
        yield return "2";
    }

    #endregion
}
