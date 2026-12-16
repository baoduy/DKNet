using DKNet.Svc.PdfGenerators;
using DKNet.Svc.PdfGenerators.Options;
using Shouldly;

namespace Svc.PdfGenerators.Tests;

/// <summary>
///     Acceptance tests for DRK-2645: no conversion path can run JavaScript in any frame — there is no opt-in —
///     and the never-raised <c>IConversionEvents</c> contract is gone.
///     Every script probe renders with <see cref="PdfGeneratorOptions.AllowPrivateNetworkRequests" /> on and
///     carries a control request the listener must receive, so a missing <c>/js*</c> hit means "script blocked",
///     never "request guard blocked". Each probe script sends a synchronous XHR, so when scripts run the hit
///     reaches the listener before the load event and the PDF.
/// </summary>
public class PdfGeneratorNoJavaScriptTests
{
    #region Methods

    [Fact]
    public void PdfGeneratorOptions_HasNoEnableJavaScriptProperty()
    {
        // Act
        var type = typeof(PdfGeneratorOptions);

        // Assert
        type.GetProperty("AllowPrivateNetworkRequests").ShouldNotBeNull();
        type.GetProperty("EnableJavaScript").ShouldBeNull();
    }

    [Fact]
    public void PdfGeneratorsAssembly_ExportsNoConversionEventTypes()
    {
        // Act
        var assembly = typeof(PdfGenerator).Assembly;

        // Assert
        assembly.GetType("DKNet.Svc.PdfGenerators.PdfGenerator").ShouldNotBeNull();
        assembly.GetType("DKNet.Svc.PdfGenerators.IConversionEvents").ShouldBeNull();
        assembly.GetType("DKNet.Svc.PdfGenerators.AsyncConversionEventHandler`1").ShouldBeNull();
        assembly.GetType("DKNet.Svc.PdfGenerators.MarkdownEventArgs").ShouldBeNull();
        assembly.GetType("DKNet.Svc.PdfGenerators.TemplateModelEventArgs").ShouldBeNull();
        assembly.GetType("DKNet.Svc.PdfGenerators.PdfEventArgs").ShouldBeNull();
    }

    [Fact]
    public void BuildLaunchArgs_NotCi_ReturnsScriptDisabledSwitch()
    {
        // Act
        var args = PdfGenerator.BuildLaunchArgs(false);

        // Assert
        args.ShouldBe(["--blink-settings=scriptEnabled=false"]);
    }

    [Fact]
    public void BuildLaunchArgs_Ci_AddsSandboxFlags()
    {
        // Act
        var args = PdfGenerator.BuildLaunchArgs(true);

        // Assert
        args.ShouldBe(["--blink-settings=scriptEnabled=false", "--no-sandbox", "--disable-setuid-sandbox"]);
    }

    [Fact]
    public async Task ConvertHtmlAsync_InlineScript_DoesNotRun()
    {
        // Arrange
        await using var listener = ProbeListener.Start();
        var html = $"""
                    <h1>probe</h1>
                    <img src="{listener.IpUrl}/img">
                    <script>{XhrScript(listener, "/js")}</script>
                    """;

        // Act
        var paths = await RenderHtmlAsync(listener, html);

        // Assert
        paths.ShouldContain("/img");
        paths.ShouldNotContain("/js");
    }

    [Fact]
    public async Task ConvertHtmlAsync_InlineEventHandler_DoesNotRun()
    {
        // Arrange — /img answers text/plain, so the image fails to decode and its onerror handler fires.
        await using var listener = ProbeListener.Start();
        var html = $"""
                    <h1>probe</h1>
                    <img src="{listener.IpUrl}/img" onerror="{XhrScript(listener, "/js-onerror")}">
                    """;

        // Act
        var paths = await RenderHtmlAsync(listener, html);

        // Assert
        paths.ShouldContain("/img");
        paths.ShouldNotContain("/js-onerror");
    }

    [Fact]
    public async Task ConvertHtmlAsync_SrcdocIframeScript_DoesNotRun()
    {
        // Arrange
        await using var listener = ProbeListener.Start();
        var html = $"""
                    <h1>probe</h1>
                    <img src="{listener.IpUrl}/img">
                    <iframe srcdoc="<script>{XhrScript(listener, "/js-srcdoc")}</script>"></iframe>
                    """;

        // Act
        var paths = await RenderHtmlAsync(listener, html);

        // Assert
        paths.ShouldContain("/img");
        paths.ShouldNotContain("/js-srcdoc");
    }

    [Fact]
    public async Task ConvertHtmlAsync_DataUrlIframeScript_DoesNotRun()
    {
        // Arrange
        await using var listener = ProbeListener.Start();
        var frameHtml = Uri.EscapeDataString($"<script>{XhrScript(listener, "/js-data")}</script>");
        var html = $"""
                    <h1>probe</h1>
                    <img src="{listener.IpUrl}/img">
                    <iframe src="data:text/html,{frameHtml}"></iframe>
                    """;

        // Act
        var paths = await RenderHtmlAsync(listener, html);

        // Assert
        paths.ShouldContain("/img");
        paths.ShouldNotContain("/js-data");
    }

    [Fact]
    public async Task ConvertHtmlAsync_CrossSiteIframeScript_DoesNotRun()
    {
        // Arrange — the page is about:blank, so the http iframe is cross-site and renders out of process.
        await using var listener = ProbeListener.Start();
        listener.ServeHtml("/frame", $"<h1>frame</h1><script>{XhrScript(listener, "/js-frame")}</script>");
        var html = $"""
                    <h1>probe</h1>
                    <iframe src="{listener.IpUrl}/frame"></iframe>
                    """;

        // Act
        var paths = await RenderHtmlAsync(listener, html);

        // Assert
        paths.ShouldContain("/frame");
        paths.ShouldNotContain("/js-frame");
    }

    [Fact]
    public async Task ConvertHtmlAsync_HeaderFooterTemplateScript_DoesNotRun()
    {
        // Arrange
        await using var listener = ProbeListener.Start();
        var html = $"""
                    <h1>probe</h1>
                    <img src="{listener.IpUrl}/img">
                    """;
        var options = new PdfGeneratorOptions
        {
            AllowPrivateNetworkRequests = true,
            HeaderHtml = $"<span>header</span><script>{XhrScript(listener, "/js-header")}</script>",
            FooterHtml = $"<span>footer</span><script>{XhrScript(listener, "/js-footer")}</script>"
        };

        // Act
        var paths = await RenderHtmlAsync(listener, html, options);

        // Assert
        paths.ShouldContain("/img");
        paths.ShouldNotContain("/js-header");
        paths.ShouldNotContain("/js-footer");
    }

    [Fact]
    public async Task ConvertMarkdownFileAsync_RawScriptInMarkdown_DoesNotRun()
    {
        // Arrange
        await using var listener = ProbeListener.Start();
        var markdown = $"""
                        # probe

                        <img src="{listener.IpUrl}/img">

                        <script>{XhrScript(listener, "/js-md")}</script>
                        """;
        var markdownPath = Path.Combine(Path.GetTempPath(), $"no-js-probe-{Guid.NewGuid():N}.md");
        var pdfPath = Path.ChangeExtension(markdownPath, ".pdf");
        await File.WriteAllTextAsync(markdownPath, markdown);
        await using var generator = new PdfGenerator(new PdfGeneratorOptions { AllowPrivateNetworkRequests = true });

        try
        {
            // Act
            var result = await generator.ConvertMarkdownFileAsync(markdownPath, pdfPath);

            // Assert
            File.Exists(result).ShouldBeTrue();
            listener.Paths.ShouldContain("/img");
            listener.Paths.ShouldNotContain("/js-md");
        }
        finally
        {
            File.Delete(markdownPath);
            if (File.Exists(pdfPath)) File.Delete(pdfPath);
        }
    }

    /// <summary>
    ///     Renders <paramref name="html" /> through <see cref="PdfGenerator.ConvertHtmlAsync" />, asserts the PDF was
    ///     written, and returns the paths <paramref name="listener" /> received during the render.
    /// </summary>
    private static async Task<IReadOnlyCollection<string>> RenderHtmlAsync(
        ProbeListener listener,
        string html,
        PdfGeneratorOptions? options = null)
    {
        var pdfPath = Path.Combine(Path.GetTempPath(), $"no-js-probe-{Guid.NewGuid():N}.pdf");
        await using var generator =
            new PdfGenerator(options ?? new PdfGeneratorOptions { AllowPrivateNetworkRequests = true });

        try
        {
            var result = await generator.ConvertHtmlAsync(html, pdfPath);
            File.Exists(result).ShouldBeTrue();
        }
        finally
        {
            if (File.Exists(pdfPath)) File.Delete(pdfPath);
        }

        // The listener records a request before it answers it, and every probe request is synchronous with the
        // render, so the paths are complete once the PDF is written.
        return listener.Paths;
    }

    /// <summary>
    ///     A script that sends a synchronous XHR to <paramref name="path" /> on the listener. It uses single quotes
    ///     only, so it can sit inside a double-quoted HTML attribute.
    /// </summary>
    private static string XhrScript(ProbeListener listener, string path) =>
        $"var x = new XMLHttpRequest(); x.open('GET', '{listener.IpUrl}{path}', false); try {{ x.send(); }} catch (e) {{ }}";

    #endregion
}
