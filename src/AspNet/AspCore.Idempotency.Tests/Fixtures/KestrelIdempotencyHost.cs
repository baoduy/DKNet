// <copyright file="KestrelIdempotencyHost.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Collections.Concurrent;
using DKNet.AspCore.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace AspCore.Idempotency.Tests.Fixtures;

/// <summary>
///     A minimal-API host on a real Kestrel socket, for replay tests whose outcome depends on what Kestrel enforces
///     (TestServer does not reject a body on a 204, for example). Counts handler calls per route.
/// </summary>
internal sealed class KestrelIdempotencyHost : IAsyncDisposable
{
    #region Fields

    private readonly WebApplication _app;

    #endregion

    #region Constructors

    private KestrelIdempotencyHost(WebApplication app, HttpClient client)
    {
        _app = app;
        Client = client;
    }

    #endregion

    #region Properties

    public HttpClient Client { get; }

    public ConcurrentDictionary<string, int> HandlerCalls { get; } = new();

    #endregion

    #region Methods

    /// <summary>Starts a host on a free loopback port, with the endpoints <paramref name="map" /> adds.</summary>
    public static async Task<KestrelIdempotencyHost> StartAsync(
        IdempotentConflictHandling conflictHandling,
        Action<KestrelIdempotencyHost, WebApplication> map,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        configureServices?.Invoke(builder.Services);
        builder.Services.AddIdempotentKey(o => o.ConflictHandling = conflictHandling);
        var app = builder.Build();

        var host = new KestrelIdempotencyHost(app, new HttpClient());
        map(host, app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        host.Client.BaseAddress = new Uri(app.Urls.First());
        return host;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }

    /// <summary>Records one handler call for <paramref name="route" /> and returns <paramref name="result" />.</summary>
    public T Handled<T>(string route, T result)
    {
        HandlerCalls.AddOrUpdate(route, 1, (_, calls) => calls + 1);
        return result;
    }

    public Task<HttpResponseMessage> PostAsync(string route, string key) =>
        Client.SendAsync(
            new HttpRequestMessage(HttpMethod.Post, route) { Headers = { { "X-Idempotency-Key", key } } },
            TestContext.Current.CancellationToken);

    #endregion
}
