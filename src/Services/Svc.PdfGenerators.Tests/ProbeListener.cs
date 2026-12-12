using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Svc.PdfGenerators.Tests;

/// <summary>
///     Loopback HTTP listener recording the path of every request Chromium sends while rendering.
///     Every path answers <c>200 OK</c> with <c>text/plain</c> <c>ok</c>, except a path given an HTML page
///     through <see cref="ServeHtml" />. Registers both <c>127.0.0.1</c> and <c>localhost</c> prefixes so neither
///     host name is rejected before it is recorded.
/// </summary>
internal sealed class ProbeListener : IAsyncDisposable
{
    #region Fields

    private readonly ConcurrentDictionary<string, string> _htmlPages = new();
    private readonly HttpListener _listener = new();
    private readonly Task _loop;
    private readonly ConcurrentQueue<string> _paths = new();

    #endregion

    #region Constructors

    private ProbeListener(int port)
    {
        IpUrl = $"http://127.0.0.1:{port}";
        LocalhostUrl = $"http://localhost:{port}";
        _listener.Prefixes.Add($"{IpUrl}/");
        _listener.Prefixes.Add($"{LocalhostUrl}/");
        _listener.Start();
        _loop = Task.Run(AcceptLoopAsync);
    }

    #endregion

    #region Properties

    public string IpUrl { get; }

    public string LocalhostUrl { get; }

    public IReadOnlyCollection<string> Paths => _paths.ToArray();

    #endregion

    #region Methods

    public static ProbeListener Start()
    {
        // HttpListener cannot bind port 0, so a free port is probed then re-bound — another process or a
        // parallel test (e.g. a Chrome instance) can take it in between, so retry with a fresh port.
        for (var attempt = 1;; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            try
            {
                return new ProbeListener(port);
            }
            catch (HttpListenerException) when (attempt < 10)
            {
            }
        }
    }

    /// <summary>Answers requests for <paramref name="path" /> with <paramref name="html" /> as <c>text/html</c>.</summary>
    public void ServeHtml(string path, string html) => _htmlPages[path] = html;

    private async Task AcceptLoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (!_listener.IsListening)
            {
                return;
            }

            var path = context.Request.Url!.AbsolutePath;
            _paths.Enqueue(path);
            var isHtml = _htmlPages.TryGetValue(path, out var html);
            context.Response.StatusCode = 200;
            context.Response.ContentType = isHtml ? "text/html" : "text/plain";
            var body = isHtml ? Encoding.UTF8.GetBytes(html!) : "ok"u8.ToArray();
            context.Response.ContentLength64 = body.Length;
            await context.Response.OutputStream.WriteAsync(body);
            context.Response.Close();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        _listener.Close();
        try
        {
            await _loop;
        }
        catch (Exception)
        {
            // listener shut down while a request was in flight
        }
    }

    #endregion
}
