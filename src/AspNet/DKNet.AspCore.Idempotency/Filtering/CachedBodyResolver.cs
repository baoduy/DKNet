// <copyright file="CachedBodyResolver.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace DKNet.AspCore.Idempotency.Filtering;

/// <summary>
///     Works out the body and content type a cached response is replayed with, from the handler result before it
///     executes (DRK-2637). <c>HttpContext.Response.ContentType</c> is not used: it is still empty at that point.
/// </summary>
internal static class CachedBodyResolver
{
    #region Fields

    private const string JsonContentType = "application/json; charset=utf-8";
    private const string TextContentType = "text/plain; charset=utf-8";

    #endregion

    #region Methods

    /// <summary>
    ///     Resolves the body and content type to store for <paramref name="result" />.
    /// </summary>
    /// <param name="result">The handler result, already unwrapped from any <c>Results&lt;…&gt;</c> union.</param>
    /// <param name="options">The serializer options for a value written as JSON.</param>
    /// <returns>
    ///     The body: raw text for a <see cref="ContentHttpResult" /> or <see cref="Utf8ContentHttpResult" />,
    ///     <c>null</c> for a result that carries no value (replayed status-only), otherwise the value serialized as
    ///     JSON. The content type: the result's own <see cref="IContentTypeHttpResult.ContentType" />, else the
    ///     default that result is written with.
    /// </returns>
    public static (string? Body, string ContentType) Resolve(object? result, JsonSerializerOptions options)
    {
        var body = result switch
        {
            ContentHttpResult content => content.ResponseContent,
            Utf8ContentHttpResult utf8 => Encoding.UTF8.GetString(utf8.ResponseContent.Span),
            IValueHttpResult { Value: { } value } => JsonSerializer.Serialize(value, options),
            IResult => null,
            _ => JsonSerializer.Serialize(result, options)
        };

        var defaultContentType = result is ContentHttpResult or Utf8ContentHttpResult
            ? TextContentType
            : JsonContentType;

        return (body, (result as IContentTypeHttpResult)?.ContentType ?? defaultContentType);
    }

    #endregion
}
