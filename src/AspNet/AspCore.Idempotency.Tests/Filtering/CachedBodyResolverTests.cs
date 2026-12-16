// <copyright file="CachedBodyResolverTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Text.Json;
using AspCore.Idempotency.Tests.Fixtures;
using DKNet.AspCore.Idempotency;
using DKNet.AspCore.Idempotency.Filtering;
using DKNet.AspCore.Idempotency.Store;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using static AspCore.Idempotency.Tests.Fixtures.FilterHarness;

namespace AspCore.Idempotency.Tests.Filtering;

/// <summary>
///     DRK-2637 R5: an empty or malformed content type, whether on the handler result or on an entry an older
///     version stored, falls back to the default and never makes a replay throw.
/// </summary>
public class CachedBodyResolverTests
{
    #region Methods

    [Theory]
    [InlineData("", "application/json; charset=utf-8")]
    [InlineData("not a media type", "application/json; charset=utf-8")]
    [InlineData("application/vnd.x+json", "application/vnd.x+json")]
    public void Resolve_WhenResultHasOwnContentType_KeepsItOnlyWhenValid(string ownContentType, string expected)
    {
        // Act
        var (body, contentType) = CachedBodyResolver.Resolve(
            TypedResults.Json(new { id = 1 }, contentType: ownContentType),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        // Assert
        body.ShouldBe("{\"id\":1}");
        contentType.ShouldBe(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a media type")]
    public async Task InvokeAsync_WhenStoredContentTypeIsInvalid_ReplaysWithJsonContentType(string storedContentType)
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore
        {
            ProcessedResult = (true, new CachedResponse
            {
                StatusCode = 201, Body = "{\"id\":1}", ContentType = storedContentType,
                CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
            })
        };
        var filter = CreateFilter(store, new IdempotencyOptions { ConflictHandling = IdempotentConflictHandling.CachedResult });

        // Act
        var replay = await filter.InvokeAsync(
            CreateContext("order-42"),
            _ => throw new InvalidOperationException("A duplicate request must not reach the handler."));

        // Assert
        var content = replay.ShouldBeOfType<ContentHttpResult>();
        content.StatusCode.ShouldBe(201);
        content.ContentType.ShouldBe("application/json; charset=utf-8");
        content.ResponseContent.ShouldBe("{\"id\":1}");
    }

    #endregion
}
