using System.Text.Json;
using DKNet.AspCore.Idempotency.Store;
using DKNet.Fw.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DKNet.AspCore.Idempotency.Filtering;

/// <summary>
///     An ASP.NET Core endpoint filter that enforces idempotency for API endpoints.
///     This filter ensures that requests with the same idempotency key are not processed multiple times,
///     preventing unintended side effects from duplicate requests caused by network timeouts or retries.
/// </summary>
/// <remarks>
///     The filter:
///     1. Validates the presence of the idempotency key header (default: X-Idempotency-Key)
///     2. Validates the idempotency key format and length
///     3. Checks if the key has been processed before
///     4. Returns cached results for duplicate requests (based on conflict handling strategy)
///     5. Caches successful responses (configurable status codes) for future duplicate requests
///     6. Uses a distributed cache for scalability across multiple application instances
/// </remarks>
internal sealed class IdempotencyEndpointFilter(
    IIdempotencyKeyStore store,
    IOptions<IdempotencyOptions> options,
    ILogger<IdempotencyEndpointFilter> logger) : IEndpointFilter
{
    #region Fields

    /// <summary>
    ///     Key used in <see cref="HttpContext.Items" /> to guard against running the idempotency logic twice
    ///     for a single request when an endpoint is covered by both a group declaration and its own
    ///     <see cref="IdempotencySetup.RequiredIdempotentKey(Microsoft.AspNetCore.Builder.RouteHandlerBuilder)" />
    ///     call.
    /// </summary>
    private const string AppliedItemsKey = "__DKNet.Idempotency.Applied";

    /// <summary>
    ///     Gets the configured idempotency options.
    /// </summary>
    private readonly IdempotencyOptions _options = options.Value;

    #endregion

    #region Methods

    /// <summary>
    ///     Captures the response body and content type (see <see cref="CachedBodyResolver" />) and caches them for
    ///     future duplicate requests.
    /// </summary>
    /// <param name="result">The unwrapped handler result whose response is cached.</param>
    /// <param name="statusCode">The HTTP status code of the response.</param>
    /// <param name="keyInfo">The composite idempotency key.</param>
    /// <param name="requestId">The request identifier for logging.</param>
    /// <returns>A completed task.</returns>
    private async ValueTask CacheResponseAsync(
        object? result,
        int? statusCode,
        IdempotentKeyInfo keyInfo,
        string requestId)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var (body, contentType) = CachedBodyResolver.Resolve(result, _options.JsonSerializerOptions);

            var cachedResponse = new CachedResponse
            {
                StatusCode = statusCode ?? 200,
                Body = body,
                ContentType = contentType,
                CreatedAt = now,
                ExpiresAt = now.Add(_options.Expiration)
            };

            await store.MarkKeyAsProcessedAsync(keyInfo, cachedResponse).ConfigureAwait(false);
            logger.LogInformation(
                "RequestId={RequestId}: Response cached. Key={Key}, StatusCode={StatusCode}, SerializedSize={Size}",
                requestId,
                keyInfo.SafeKey,
                statusCode,
                body?.Length ?? 0);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(
                ex,
                "RequestId={RequestId}: Failed to serialize response for caching. Key={Key}, Type={ResponseType}. " +
                "Marking as processed without caching result.",
                requestId,
                keyInfo.SafeKey,
                result?.GetType().Name ?? "unknown");
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "RequestId={RequestId}: Unexpected error while caching response for idempotency key={Key}. " +
                "Continuing without cache.",
                requestId,
                keyInfo.SafeKey);
        }
    }

    /// <summary>
    ///     Caches the response if the status code is configured for caching.
    ///     A <see cref="Results{TResult1,TResult2}" /> union is unwrapped first, so the result it carries decides.
    ///     An <see cref="IResult" /> whose status is decided only when it executes (one that is neither an
    ///     <see cref="IStatusCodeHttpResult" /> nor an <see cref="EmptyHttpResult" />)
    ///     is not cached, because it executes after every endpoint filter has returned. Nor is a result whose body
    ///     the filter cannot capture (<see cref="CachedBodyKind.NotCacheable" />, for example server-sent events).
    /// </summary>
    /// <param name="context">The endpoint filter invocation context containing HTTP context.</param>
    /// <param name="result">The result from the endpoint handler.</param>
    /// <param name="keyInfo">The composite idempotency key for caching.</param>
    /// <param name="requestId">The request identifier for logging.</param>
    /// <returns>A completed task.</returns>
    private async ValueTask CacheResponseIfApplicableAsync(
        EndpointFilterInvocationContext context,
        object? result,
        IdempotentKeyInfo keyInfo,
        string requestId)
    {
        // A Results<T1, ...> union carries the real result inside; cache that, not the wrapper.
        while (result is INestedHttpResult nested) result = nested.Result;

        if (result is IResult and not IStatusCodeHttpResult and not EmptyHttpResult)
        {
            logger.LogDebug(
                "RequestId={RequestId}: Not caching response. Result {ResultType} decides its status code when it executes. Key={Key}",
                requestId,
                result.GetType().Name,
                keyInfo.SafeKey);

            // Its status is known once it has executed: a failure releases the reservation before the response
            // is sent, so a retry runs again; below 400 the reservation is kept, as for any other result.
            var response = context.HttpContext.Response;
            if (!response.HasStarted)
                response.OnStarting(() => response.StatusCode >= StatusCodes.Status400BadRequest
                    ? TryReleaseAsync(keyInfo, requestId).AsTask()
                    : Task.CompletedTask);
            return;
        }

        var statusCode = result is IStatusCodeHttpResult r ? r.StatusCode : context.HttpContext.Response.StatusCode;

        // Check if status code should be cached
        var effectiveStatusCode = statusCode ?? StatusCodes.Status200OK;
        if (!ShouldCacheStatusCode(effectiveStatusCode))
        {
            logger.LogDebug(
                "RequestId={RequestId}: Not caching response. StatusCode={StatusCode} is not configured for caching. Key={Key}",
                requestId,
                statusCode,
                keyInfo.SafeKey);

            // A failed request releases its reservation so a retry runs again. A status below 400 keeps it:
            // the command may have committed, and a re-run is worse than a 409.
            if (effectiveStatusCode >= StatusCodes.Status400BadRequest)
                await TryReleaseAsync(keyInfo, requestId).ConfigureAwait(false);
            return;
        }

        // A body the filter cannot capture is never replayed; the reservation is kept, as for any result below 400.
        if (CachedBodyResolver.Classify(result) == CachedBodyKind.NotCacheable)
        {
            logger.LogDebug(
                "RequestId={RequestId}: Not caching response. Result {ResultType} writes a body that cannot be cached. Key={Key}",
                requestId,
                result!.GetType().Name,
                keyInfo.SafeKey);
            return;
        }

        await CacheResponseAsync(result, statusCode, keyInfo, requestId)
            .ConfigureAwait(false);
    }

    private IdempotentKeyInfo GetIdempotentKeyInfo(EndpointFilterInvocationContext context)
    {
        var idempotencyKey = context.HttpContext.Request.Headers[_options.IdempotencyHeaderKey].FirstOrDefault();
        var endpoint = context.HttpContext.GetEndpoint();
        var routeTemplate = ((endpoint as RouteEndpoint)?.RoutePattern.RawText
                             ?? endpoint?.Metadata.GetMetadata<IRouteDiagnosticsMetadata>()?.Route
                             ?? context.HttpContext.Request.Path.Value
                             ?? "/").ToUpperInvariant();
        var httpMethod = context.HttpContext.Request.Method.ToUpperInvariant();
        var scope = _options.KeyScopeResolver is not null
            ? (_options.KeyScopeResolver.Invoke(context.HttpContext) ?? string.Empty)
            : IdempotencyKeyScopeResolver.Resolve(context.HttpContext, _options);

        return new IdempotentKeyInfo
        {
            IdempotentKey = idempotencyKey,
            Endpoint = routeTemplate,
            Method = httpMethod,
            Scope = scope
        };
    }

    /// <summary>
    ///     Handles a duplicate request by returning a 409 Conflict or the cached response. A duplicate whose
    ///     original is still in flight always gets a 409 saying it is still being processed. A cached response
    ///     stored without a body is replayed with its status code only.
    /// </summary>
    /// <param name="existingResult">The result from the cache containing the duplicate flag and cached response.</param>
    /// <param name="keyInfo">The idempotency key for logging.</param>
    /// <param name="requestId">The request identifier for logging.</param>
    /// <returns>
    ///     A problem response, the cached response text result, or a status-only result when the cached body is
    ///     <c>null</c>.
    /// </returns>
    private object? HandleDuplicateRequest(
        (bool processed, CachedResponse? response) existingResult,
        IdempotentKeyInfo keyInfo,
        string requestId)
    {
        logger.LogInformation(
            "RequestId={RequestId}: Duplicate request detected. Key={Key}, Strategy={Strategy}",
            requestId,
            keyInfo.SafeKey,
            _options.ConflictHandling);

        if (existingResult.response is null)
        {
            logger.LogWarning(
                "RequestId={RequestId}: Returning 409 Conflict, the original request is still in flight. Key={Key}",
                requestId,
                keyInfo.SafeKey);
            return TypedResults.Problem(
                $"The request with the same idempotent key `{keyInfo.SafeKey}` is still being processed.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (_options.ConflictHandling == IdempotentConflictHandling.ConflictResponse)
        {
            logger.LogWarning(
                "RequestId={RequestId}: Returning 409 Conflict for duplicate request. Key={Key}",
                requestId,
                keyInfo.SafeKey);
            return TypedResults.Problem(
                $"The request with the same idempotent key `{keyInfo.SafeKey}` has already been processed.",
                statusCode: StatusCodes.Status409Conflict);
        }

        logger.LogInformation(
            "RequestId={RequestId}: Returning cached response for duplicate request. Key={Key}, StatusCode={StatusCode}",
            requestId,
            keyInfo.SafeKey,
            existingResult.response.StatusCode);

        // A value-less response was stored without a body: replay the status alone, with no body or content type.
        if (existingResult.response.Body is not { } body)
            return TypedResults.StatusCode(existingResult.response.StatusCode);

        return TypedResults.Text(
            body,
            CachedBodyResolver.ValidContentType(existingResult.response.ContentType, CachedBodyResolver.JsonContentType),
            statusCode: existingResult.response.StatusCode);
    }

    /// <summary>
    ///     Invokes the idempotency endpoint filter.
    ///     This method intercepts the endpoint invocation to implement idempotent request processing.
    /// </summary>
    /// <param name="context">The endpoint filter invocation context containing the HTTP context and endpoint metadata.</param>
    /// <param name="next">The next endpoint filter or endpoint handler delegate in the pipeline.</param>
    /// <returns>
    ///     The result from the endpoint handler if the key is new, or:
    ///     - A cached response if the key was already processed and conflict handling is set to return cached results
    ///     - A 409 Conflict problem response if the key was already processed and conflict handling is set to return conflicts
    ///     - A 400 Bad Request if validation fails (missing, invalid format, or exceeds length)
    /// </returns>
    /// <remarks>
    ///     The filter creates a composite key from the HTTP method, route template, and idempotency key to support
    ///     the same key being used across different endpoints and methods. Only responses with configurable status codes
    ///     are cached to prevent caching error responses. An <see cref="IResult" /> whose status code is decided when it
    ///     executes is not cached.
    /// </remarks>
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.Items.ContainsKey(AppliedItemsKey))
            return await next(context).ConfigureAwait(false);

        context.HttpContext.Items[AppliedItemsKey] = true;

        var requestId = context.HttpContext.TraceIdentifier;
        var idempotencyKeyInfo = GetIdempotentKeyInfo(context);

        // Validate idempotency key
        var validationResult = ValidateIdempotencyKey(idempotencyKeyInfo, requestId);
        if (validationResult is not null) return validationResult;

        // Check for duplicate request
        var existingResult = await store.IsKeyProcessedAsync(idempotencyKeyInfo).ConfigureAwait(false);
        if (existingResult.processed) return HandleDuplicateRequest(existingResult, idempotencyKeyInfo, requestId);

        logger.LogDebug(
            "RequestId={RequestId}: New request detected, proceeding with processing. Key={Key}",
            requestId,
            idempotencyKeyInfo.SafeKey);

        // Process the request; a handler that throws releases its reservation so a retry runs again.
        object? result;
        try
        {
            result = await next(context).ConfigureAwait(false);
        }
        catch
        {
            await TryReleaseAsync(idempotencyKeyInfo, requestId).ConfigureAwait(false);
            throw;
        }

        // Cache the response if appropriate
        await CacheResponseIfApplicableAsync(context, result, idempotencyKeyInfo, requestId)
            .ConfigureAwait(false);

        logger.LogDebug("RequestId={RequestId}: Returning result to the client", requestId);
        return result;
    }

    /// <summary>
    ///     Determines if a given HTTP status code should be cached based on configuration.
    /// </summary>
    /// <param name="statusCode">The HTTP status code to check.</param>
    /// <returns>True if the status code is within the cacheable range or in additional cacheable codes; false otherwise.</returns>
    private bool ShouldCacheStatusCode(int statusCode)
    {
        if (statusCode >= _options.MinStatusCodeForCaching && statusCode <= _options.MaxStatusCodeForCaching)
            return true;

        return _options.AdditionalCacheableStatusCodes.Contains(statusCode);
    }

    /// <summary>
    ///     Releases the key's in-flight reservation. A release failure is logged and swallowed, so it never
    ///     replaces the handler's own exception or result; the reservation then expires on its own.
    /// </summary>
    /// <param name="keyInfo">The idempotency key whose reservation is released.</param>
    /// <param name="requestId">The request identifier for logging.</param>
    /// <returns>A completed task.</returns>
    private async ValueTask TryReleaseAsync(IdempotentKeyInfo keyInfo, string requestId)
    {
        try
        {
            await store.ReleaseKeyAsync(keyInfo).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "RequestId={RequestId}: Failed to release the in-flight reservation. Key={Key}",
                requestId,
                keyInfo.SafeKey);
        }
    }

    /// <summary>
    ///     Validates the idempotency key with three-layer validation (presence, length, format).
    /// </summary>
    private object? ValidateIdempotencyKey(IdempotentKeyInfo info, string requestId)
    {
        var rs = info.IsValid(_options);
        if (rs.IsFailed)
        {
            logger.LogWarning(
                "RequestId={RequestId}: Idempotency header '{HeaderName}' is invalid: {Error}.",
                requestId,
                _options.IdempotencyHeaderKey,
                rs.Errors[0].Message);

            return TypedResults.Problem(
                $"The '{_options.IdempotencyHeaderKey}' header is invalid. {rs.Errors[0].Message}",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return null;
    }

    #endregion
}