// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Author: DRUNK Coding Team
// File: AntiforgeryGuardAbortTests.cs
// Description: The guard's refusal write honours the request's abort token (DRK-3169 D4, Sonar S8949).

using System.Text;
using DKNet.AspCore.Extensions.Antiforgery;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace AspCore.Extensions.Tests.Antiforgery;

public class AntiforgeryGuardAbortTests
{
    #region Methods

    [Fact]
    public async Task InvokeAsync_RefusedPostNotAborted_Writes400ProblemBody()
    {
        var context = CreateTokenlessPost(CancellationToken.None);
        var nextCalled = false;
        var guard = new AntiforgeryGuardMiddleware(_ => { nextCalled = true; return Task.CompletedTask; },
            new UnusedAntiforgery(), new AntiforgeryGuardOptions());

        await guard.InvokeAsync(context);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        context.Response.ContentType.ShouldBe("application/problem+json");
        var body = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        body.ShouldContain("\"message\":\"The antiforgery token is missing or invalid.\"");
    }

    [Fact]
    public async Task InvokeAsync_RefusedPostAlreadyAborted_CancelsTheWrite()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = CreateTokenlessPost(aborted.Token);
        var guard = new AntiforgeryGuardMiddleware(_ => Task.CompletedTask,
            new UnusedAntiforgery(), new AntiforgeryGuardOptions());

        await Should.ThrowAsync<OperationCanceledException>(() => guard.InvokeAsync(context));

        ((MemoryStream)context.Response.Body).Length.ShouldBe(0);
    }

    // A state-changing request with neither a bearer token nor the antiforgery header: the guard refuses it
    // without ever asking IAntiforgery.
    private static DefaultHttpContext CreateTokenlessPost(CancellationToken requestAborted)
    {
        var context = new DefaultHttpContext { RequestAborted = requestAborted };
        context.Request.Method = HttpMethods.Post;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class UnusedAntiforgery : IAntiforgery
    {
        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => throw new NotSupportedException();

        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => throw new NotSupportedException();

        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => throw new NotSupportedException();

        public Task ValidateRequestAsync(HttpContext httpContext) => throw new NotSupportedException();

        public void SetCookieTokenAndHeader(HttpContext httpContext) => throw new NotSupportedException();
    }

    #endregion
}
