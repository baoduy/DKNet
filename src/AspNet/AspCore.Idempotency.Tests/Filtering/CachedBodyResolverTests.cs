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
///     DRK-2637 R5 (D12): every result is classified as body-less, raw text, value or not cacheable, and an empty or
///     malformed content type, on the handler result or on an entry an older version stored, falls back to the
///     default and never makes a replay throw.
/// </summary>
public class CachedBodyResolverTests
{
    #region Fields

    /// <summary>
    ///     Every public status result in <c>Microsoft.AspNetCore.Http.HttpResults</c>, with the class R5 gives it.
    ///     A type the framework adds later fails <see cref="Classify_EveryPublicStatusResultType_HasItsExpectedKind" />
    ///     until it is classified here.
    /// </summary>
    private static readonly Dictionary<string, CachedBodyKind> ExpectedKinds = new()
    {
        ["Accepted"] = CachedBodyKind.BodyLess,
        ["AcceptedAtRoute"] = CachedBodyKind.BodyLess,
        ["BadRequest"] = CachedBodyKind.BodyLess,
        ["Conflict"] = CachedBodyKind.BodyLess,
        ["Created"] = CachedBodyKind.BodyLess,
        ["CreatedAtRoute"] = CachedBodyKind.BodyLess,
        ["InternalServerError"] = CachedBodyKind.BodyLess,
        ["NoContent"] = CachedBodyKind.BodyLess,
        ["NotFound"] = CachedBodyKind.BodyLess,
        ["Ok"] = CachedBodyKind.BodyLess,
        ["StatusCodeHttpResult"] = CachedBodyKind.BodyLess,
        ["UnauthorizedHttpResult"] = CachedBodyKind.BodyLess,
        ["UnprocessableEntity"] = CachedBodyKind.BodyLess,
        ["ContentHttpResult"] = CachedBodyKind.RawText,
        ["Utf8ContentHttpResult"] = CachedBodyKind.RawText,
        ["Accepted`1"] = CachedBodyKind.Value,
        ["AcceptedAtRoute`1"] = CachedBodyKind.Value,
        ["BadRequest`1"] = CachedBodyKind.Value,
        ["Conflict`1"] = CachedBodyKind.Value,
        ["Created`1"] = CachedBodyKind.Value,
        ["CreatedAtRoute`1"] = CachedBodyKind.Value,
        ["InternalServerError`1"] = CachedBodyKind.Value,
        ["JsonHttpResult`1"] = CachedBodyKind.Value,
        ["NotFound`1"] = CachedBodyKind.Value,
        ["Ok`1"] = CachedBodyKind.Value,
        ["ProblemHttpResult"] = CachedBodyKind.Value,
        ["UnprocessableEntity`1"] = CachedBodyKind.Value,
        ["ValidationProblem"] = CachedBodyKind.Value,
        ["ServerSentEventsResult`1"] = CachedBodyKind.NotCacheable
    };

    #endregion

    #region Methods

    [Fact]
    public void Classify_EveryPublicStatusResultType_HasItsExpectedKind()
    {
        // Arrange
        var statusResultTypes = typeof(Ok).Assembly.GetExportedTypes()
            .Where(t => t.Namespace == typeof(Ok).Namespace && t.GetInterfaces().Contains(typeof(IStatusCodeHttpResult)))
            .ToList();

        // Act
        var actual = statusResultTypes.ToDictionary(t => t.Name, CachedBodyResolver.Classify);

        // Assert - a new or reclassified framework type shows up here by name
        actual.ShouldBe(ExpectedKinds, ignoreOrder: true);
    }

    [Fact]
    public void Classify_WhenResultIsBareString_IsRawText() =>
        CachedBodyResolver.Classify("hello").ShouldBe(CachedBodyKind.RawText);

    [Fact]
    public void Classify_WhenResultIsNull_IsValue() =>
        CachedBodyResolver.Classify((object?)null).ShouldBe(CachedBodyKind.Value);

    [Fact]
    public void Classify_WhenValueResultHasNullValue_IsBodyLess() =>
        CachedBodyResolver.Classify(TypedResults.Ok<object?>(null)).ShouldBe(CachedBodyKind.BodyLess);

    [Fact]
    public void Resolve_WhenResultIsBareString_StoresRawTextAsPlainText() =>
        CachedBodyResolver.Resolve("hello", new JsonSerializerOptions())
            .ShouldBe(("hello", "text/plain; charset=utf-8"));

    [Fact]
    public async Task InvokeAsync_WhenResultIsServerSentEvents_NeitherCachesNorReleases()
    {
        // Arrange
        var store = new FakeIdempotencyKeyStore();
        var filter = CreateFilter(store, new IdempotencyOptions { ConflictHandling = IdempotentConflictHandling.CachedResult });

        // Act
        await filter.InvokeAsync(
            CreateContext("order-42"),
            _ => ValueTask.FromResult<object?>(TypedResults.ServerSentEvents(Events())));

        // Assert
        store.MarkCalls.ShouldBe(0);
        store.ReleaseCalls.ShouldBe(0);
    }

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

    private static async IAsyncEnumerable<string> Events()
    {
        yield return "1";
        await Task.CompletedTask;
    }

    #endregion
}
