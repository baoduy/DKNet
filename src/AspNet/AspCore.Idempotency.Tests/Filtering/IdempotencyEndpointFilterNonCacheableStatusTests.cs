// <copyright file="IdempotencyEndpointFilterNonCacheableStatusTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Net;
using AspCore.Idempotency.Tests.Fixtures;

namespace AspCore.Idempotency.Tests.Filtering;

public class IdempotencyEndpointFilterNonCacheableStatusTests(ApiFixtureThrowConflict fixture)
    : IClassFixture<ApiFixtureThrowConflict>
{
    #region Methods

    [Fact]
    public async Task InvokeAsync_WhenResultStatusCodeIsNotCacheable_FirstRequestSucceedsWithoutCachingResponse()
    {
        // Arrange - handler result (404) falls outside the default 200-299 caching range, so
        // CacheResponseIfApplicableAsync's ShouldCacheStatusCode check skips caching the response body.
        var client = fixture.CreateClient();
        var idempotencyKey = Guid.NewGuid().ToString();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/rejects");
        request.Headers.Add("X-Idempotency-Key", idempotencyKey);

        // Act
        var response = await client.SendAsync(request);

        // Assert
        ((int)response.StatusCode).ShouldBe((int)HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task InvokeAsync_WhenRetryFollowsNotCacheableFailureStatus_RetryReachesHandlerInsteadOf409()
    {
        // Arrange - DRK-2642 D3: /api/rejects always answers 404, which is never cached. The failed request
        // must release its in-flight reservation, so the same-key retry reaches the handler again.
        var client = fixture.CreateClient();
        var idempotencyKey = Guid.NewGuid().ToString();

        // Act
        var responses = new List<HttpResponseMessage>();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/rejects");
            request.Headers.Add("X-Idempotency-Key", idempotencyKey);
            responses.Add(await client.SendAsync(request));
        }

        // Assert
        ((int)responses[0].StatusCode).ShouldBe((int)HttpStatusCode.NotFound);
        ((int)responses[1].StatusCode).ShouldBe((int)HttpStatusCode.NotFound);
    }

    #endregion
}
