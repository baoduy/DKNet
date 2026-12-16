// <copyright file="CachedBodyResolver.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace DKNet.AspCore.Idempotency.Filtering;

/// <summary>
///     How a handler result's body is cached (DRK-2637, rule R5).
/// </summary>
internal enum CachedBodyKind
{
    /// <summary>Writes no body: stored with a <c>null</c> body and replayed with its status code only.</summary>
    BodyLess,

    /// <summary>Writes raw text: stored and replayed as that text.</summary>
    RawText,

    /// <summary>Writes a value as JSON: stored as the serialized value.</summary>
    Value,

    /// <summary>Writes a body the filter cannot capture (for example server-sent events): never cached.</summary>
    NotCacheable
}

/// <summary>
///     Works out the body and content type a cached response is replayed with, from the handler result before it
///     executes (DRK-2637). <c>HttpContext.Response.ContentType</c> is not used: it is still empty at that point.
/// </summary>
internal static class CachedBodyResolver
{
    #region Fields

    internal const string JsonContentType = "application/json; charset=utf-8";
    private const string TextContentType = "text/plain; charset=utf-8";

    /// <summary>
    ///     The status results known to write no body. Any other status result that is neither a value nor raw text
    ///     is <see cref="CachedBodyKind.NotCacheable" />, so a result type this list does not know is never replayed
    ///     as an empty response.
    /// </summary>
    private static readonly HashSet<Type> BodyLessTypes =
    [
        typeof(Ok), typeof(Created), typeof(CreatedAtRoute), typeof(Accepted), typeof(AcceptedAtRoute),
        typeof(NoContent), typeof(StatusCodeHttpResult), typeof(BadRequest), typeof(Conflict), typeof(NotFound),
        typeof(UnprocessableEntity), typeof(UnauthorizedHttpResult), typeof(InternalServerError),
        typeof(EmptyHttpResult)
    ];

    #endregion

    #region Methods

    /// <summary>
    ///     Classifies a result type: raw text, a body-less type on the allowlist, a value written as JSON, or an
    ///     <see cref="IResult" /> the filter cannot capture. A type that is not an <see cref="IResult" /> is a value.
    /// </summary>
    /// <param name="type">The result type; an open generic type definition is accepted.</param>
    /// <returns>How a result of that type is cached.</returns>
    public static CachedBodyKind Classify(Type type)
    {
        if (type == typeof(string) || type == typeof(ContentHttpResult) || type == typeof(Utf8ContentHttpResult))
            return CachedBodyKind.RawText;
        if (BodyLessTypes.Contains(type)) return CachedBodyKind.BodyLess;

        var interfaces = type.GetInterfaces();
        if (interfaces.Contains(typeof(IValueHttpResult))) return CachedBodyKind.Value;
        return interfaces.Contains(typeof(IResult)) ? CachedBodyKind.NotCacheable : CachedBodyKind.Value;
    }

    /// <summary>
    ///     Classifies a handler result: as <see cref="Classify(Type)" />, except that a value result whose value is
    ///     <c>null</c> is body-less and a <c>null</c> result is a value.
    /// </summary>
    /// <param name="result">The handler result, already unwrapped from any <c>Results&lt;…&gt;</c> union.</param>
    /// <returns>How the result is cached.</returns>
    public static CachedBodyKind Classify(object? result) => result switch
    {
        null => CachedBodyKind.Value,
        IValueHttpResult { Value: null } => CachedBodyKind.BodyLess,
        _ => Classify(result.GetType())
    };

    /// <summary>
    ///     Resolves the body and content type to store for a cacheable <paramref name="result" />.
    /// </summary>
    /// <param name="result">
    ///     The handler result, already unwrapped from any <c>Results&lt;…&gt;</c> union; never one that
    ///     <see cref="Classify(object)" /> reports as <see cref="CachedBodyKind.NotCacheable" />.
    /// </param>
    /// <param name="options">The serializer options for a value written as JSON.</param>
    /// <returns>
    ///     The body: raw text, the value serialized as JSON, or <c>null</c> for a body-less result (replayed
    ///     status-only). The content type: the result's own <see cref="IContentTypeHttpResult.ContentType" /> when it
    ///     is a valid media type, else the default that class of result is written with.
    /// </returns>
    public static (string? Body, string ContentType) Resolve(object? result, JsonSerializerOptions options)
    {
        var kind = Classify(result);
        var body = kind switch
        {
            CachedBodyKind.RawText => result switch
            {
                ContentHttpResult content => content.ResponseContent,
                Utf8ContentHttpResult utf8 => Encoding.UTF8.GetString(utf8.ResponseContent.Span),
                _ => (string)result!
            },
            CachedBodyKind.Value => JsonSerializer.Serialize(
                result is IValueHttpResult valueResult ? valueResult.Value : result,
                options),
            _ => null
        };

        var defaultContentType = kind == CachedBodyKind.RawText ? TextContentType : JsonContentType;
        return (body, ValidContentType((result as IContentTypeHttpResult)?.ContentType, defaultContentType));
    }

    /// <summary>
    ///     Returns <paramref name="contentType" /> when it parses as a media type, else <paramref name="fallback" />,
    ///     so an empty or malformed value can never make a replay throw.
    /// </summary>
    /// <param name="contentType">The content type to check.</param>
    /// <param name="fallback">The content type used instead.</param>
    /// <returns>A content type that parses as a media type.</returns>
    public static string ValidContentType(string? contentType, string fallback) =>
        MediaTypeHeaderValue.TryParse(contentType, out _) ? contentType! : fallback;

    #endregion
}
