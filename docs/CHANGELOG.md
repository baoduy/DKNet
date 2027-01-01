# DKNet Framework Changelog

All notable changes to the DKNet Framework will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- `DKNet.AspCore.Extensions` can now fill a request member from a named HTTP request header.
  `[FromRequestHeader("Idempotency-Key")]` on a request property — one required constructor argument, the
  header name, exposed as `HeaderName` — is populated before validation and before the handler runs by the
  same `AddContextualRequestPopulation()` registration that already powers `[FromClaim]`, so it needs no
  second registration and no route-level code. Header-name matching is case-insensitive, a header sent more
  than once fills the member with the first value sent, a caller-supplied body value for the member is always
  overwritten, and the property needs a `set` or `init` or startup throws — the same rules `[FromClaim]`
  follows. Three differences are worth knowing before you build on it. A **missing header is not a refusal**:
  the member holds its type's default and the request is still dispatched, so requiring a header stays the job
  of a filter. A header-filled member **takes the configured `SystemAccountFallback`** wherever a claim-filled
  one would (a fallback is set and the group's `RequireAuthorization` is `false`), which means an absent header
  leaves a *constant* value there rather than an empty one — something a service using the member as an
  idempotency key needs to account for (this describes the mechanism as it stood when this note was written;
  that knob is removed later in this same `[Unreleased]` cycle, see [Removed](#removed) below). And a **header
  is never an authorization signal**: unlike a claim it is supplied by the caller, so the declaration is a
  binding convenience only, never proof of identity. The published OpenAPI operation declares the header as an
  `in: header` parameter — unlike `[FromClaim]`, which is hidden entirely, the caller has to know to send it —
  while the member itself stays absent from the published
  request body. See [DKNet.AspCore.Extensions](DKNet.AspCore.Extensions/index.md).
- The SlimBus CRUD generator now reports `DKCRUDGEN010` (Info) when a `[CrudCreate]`/`[CrudUpdate]`/`[CrudAction]`
  member already resolves to the name `Delete{Entity}Request`. That collision has always made the generator skip the
  generated delete request and fall back to the request-less `MapDeleteById<TEntity, TKey>()`; the diagnostic names the
  entity, the colliding member and the request name it took, so the fallback is no longer silent. Severity is `Info`:
  the build still succeeds and the entity's DELETE route keeps working unchanged — only the delete request you could
  hang a validation rule on is missing, which renaming the member restores. See
  [DKNet.SlimBus.Generators](DKNet.SlimBus.Generators/index.md).
- `DKNet.EfCore.AuditLogs` can now stamp `CreatedBy`/`UpdatedBy` from the signed-in user. Implement the new
  `ICurrentUserProvider` (one member, `string? GetCurrentUser()`, returning `null`/empty when there is no user) and
  register it with `services.AddCurrentUserProvider<TDbContext, TProvider>()` — an application-wide, scoped,
  first-caller-wins registration that attaches `EfCoreAuditHook` to `TDbContext` itself, so it needs no publisher
  and no second registration call, and never overwrites an `AuditLogOptions` an earlier
  `AddEfCoreAuditHook`/`AddEfCoreAuditLogs` registered, whichever order the two run in. The hook stamps
  `CreatedBy`/`CreatedOn` on `Added` entries and `UpdatedBy`/`UpdatedOn` on `Modified` ones **before** it captures
  the audit entries, so a published entry carries the same values the row was saved with; a value a domain method
  recorded in the same change set is never replaced. `DKNet.EfCore.DataAuthorization`'s `DataOwnerHook` takes the
  same provider and stamps `OwnedBy` alone for any save where it returns a non-empty user — with no provider
  registered, or one that returns nothing for that save, the ownership key keeps filling the audit fields exactly
  as before, so existing applications need no change. Both providers are optional and each works without the
  other. The returned value reaches every registered `IAuditLogPublisher` **unmasked**, so an application under a
  personal-data rule should return a stable non-personal identifier (for example a subject id) rather than an email
  address. See [DKNet.EfCore.AuditLogs](DKNet.EfCore.AuditLogs/index.md).
- Generated CRUD endpoints can now be excluded per route, not only per operation kind.
  `CrudMapOptions.Exclude(params string[] routeNames)` withdraws the one route carrying each name and leaves
  the entity's other routes of the same kind published at their existing addresses — so a single
  `[CrudUpdate]`/`[CrudAction]` member can be dropped without taking `Update` or `Action` down wholesale. The
  names are the same ones `Configure(string, …)` takes, and they go through the same validation:
  `Map{Entity}Crud` throws `ArgumentException` at registration for a name the entity has no route for, so an
  exclusion that matches nothing fails loudly instead of leaving the route live. Nothing is excluded by default.
- Generated CRUD endpoints can now be configured per route and per operation kind.
  `CrudMapOptions.Configure(CrudOp, Action<RouteHandlerBuilder>)` applies a setting — `RequireAuthorization`
  first of all — to every generated route of that operation kind, and
  `CrudMapOptions.Configure(string routeName, Action<RouteHandlerBuilder>)` applies one to a single named
  route. Both are additive and chainable; for a given route, operation-kind settings run before name
  settings. A route's name is `GetById`, `GetList`, `Create` or `Delete` for the four fixed operations and the
  `[CrudUpdate]`/`[CrudAction]` member's own C# method name for the rest. `Map{Entity}Crud` validates every
  configured name before mapping anything, so an unknown name throws `ArgumentException` at registration
  rather than silently dropping the setting; a name belonging to an excluded operation is validated and then
  dropped with the route. Two routes of one entity resolving to the same name is the new `DKCRUDGEN009`.
- `[SensitiveData]` now accepts optional role names (`[SensitiveData("pricing", "audit")]`, `Roles` never null).
  `DKNet.EfCore.DtoGenerator` carries the declaration from the entity onto the generated response model, and
  `JsonSerializerOptions.UseRoleAwareSensitiveData(ISensitiveDataPrincipalAccessor)` in
  `DKNet.EfCore.Extensions` lets a host omit the property from JSON responses for callers outside those roles —
  absent from the payload, not null or masked. Opt-in per options instance and fail-closed (no identity, or an
  unauthenticated one, withholds the property); naming no role admits any authenticated caller. Audit-log
  redaction and hosts that do not opt in are unchanged. The `DtoGenerator` no longer emits an uncompilable
  `new[] {  }` for an empty `params` array attribute argument.
- `[RaisesEvent]` convention forms now accept `Exclude`/`Include` named arguments to shape the automatically
  composed payload record — mutually exclusive, resolved against the entity's properties at build time
  (`DKRAISEVT009`/`DKRAISEVT010`/`DKRAISEVT011`), and never affecting the composed event name.
- Consolidated repository-wide documentation in `docs/` folder
- Comprehensive getting started guide
- Configuration and setup documentation
- Examples and recipes section
- API reference documentation
- Migration guide for breaking changes
- FAQ and best practices section
- `Base64StringExtensions`' five methods (`DKNet.Svc.Encryption`) are now `this string` extension methods;
  existing static-style call sites still compile.
- `AddErrorResponses` (`DKNet.AspCore.Extensions`) now also shapes an unhandled exception's response, with no
  second registration call: it registers an `IExceptionHandler` and wires `UseExceptionHandler()` for the host.
  `ErrorResponseOptions.UnhandledError` supplies a custom body in place of the library's own (a fixed message
  outside `Development`, the exception's own message inside it); `ErrorSource.Unhandled` and
  `ErrorResponseContext.Exception` let `StatusCode`/`Customize` see and react to it the same way they already
  react to a failed command or refused input. The call is idempotent — a second one registers nothing twice.
  Endpoints the fluent mappers registered are covered by the endpoint filter `ProducesCommons()` adds; an endpoint
  registered outside those mappers is covered in `Production` but still answers with the developer-exception page
  in `Development`. See
  [One error-response setting](DKNet.AspCore.Extensions/shape-error-responses.md#one-error-response-setting).
- Non-generic `AddIdempotentKey(Action<IdempotencyOptions>? config = null)` (`DKNet.AspCore.Idempotency`) enables
  idempotency with no store named and no infrastructure at all — no database, cache, Redis, or connection string.
  It registers a new in-process store that reserves each key atomically within the process, adds no options
  (it reuses `Expiration` and `InFlightReservationTimeout`) and no package reference, and never serves a key past
  its `Expiration`. Expired entries are evicted by a sweep that runs every 256 writes, so an idle process can hold
  up to 255 already-expired entries until the next sweep reclaims them. Keys are process-local, lost on restart,
  and not shared between instances, so it is for local
  development and unit tests only; the app logs one startup warning saying so while it is the store serving
  requests. An explicitly named store replaces it whichever order the two registrations run in, so existing
  registrations keep behaving exactly as before.

### Changed
- **Breaking (behaviour):** `DKNet.EfCore.DtoGenerator` now treats `IReadOnlyCollection<T>`, `IReadOnlyList<T>` and
  `HashSet<T>` as collections, exactly like `List<T>`, `IList<T>`, `ICollection<T>` and `IEnumerable<T>`. Under the
  default `IgnoreComplexType = true`, a navigation of one of those shapes (for example
  `IReadOnlyCollection<OrderLine> Lines` over an entity) is now left out of every generated `[GenerateDto]` DTO, as
  documented, and is always left out of `[RaisesEvent]` payload records. Before, it was emitted as
  `= null!;` and leaked child entities into API responses and published events. Code that reads such a property
  on a generated type now fails with `CS1061`; to keep it, name it in `Include = [nameof(Order.Lines)]` or set
  `IgnoreComplexType = false` on that DTO. A kept non-nullable collection of those shapes (such as
  `IReadOnlyList<string> Tags`) now gets `= [];` instead of `= null!;`. `ISet<T>` and `IReadOnlySet<T>` are
  unchanged. See [DKNet.EfCore.DtoGenerator](DKNet.EfCore.DtoGenerator/index.md).
- **Breaking (behaviour):** `DKNet.FluentValidation.Extensions` now runs the SQL-injection check on every request type
  marked `[InputSafetyGuard]`: `InputSafetyGuardAttribute.CheckSqlPatterns` defaults to `true` instead of `false`. The
  SQL list, used by the guard and by the per-field `NoSqlInjectionPatterns` rule alike, also refuses `SELECT` followed
  by `FROM` on the same line, `UPDATE <name> SET` (the name may be dot-qualified, such as `dto.Accounts`),
  `ALTER TABLE`, `CREATE TABLE`, `MERGE INTO`, and `EXEC`/`EXECUTE` followed by an `sp_`/`xp_` or dot-qualified name
  (`dbo.DoWork`). Keywords still match as whole words, ignoring case, so `Selected items from stock`,
  `Executive summary` and `Exec team meeting` pass, while `Please select one from the list` and
  `Update profile set to private` are now refused. Every pattern refused before is still refused, with the same
  `input.sql-pattern` code and message. To keep the previous behaviour on a type, mark it
  `[InputSafetyGuard(CheckSqlPatterns = false)]`; the script-markup check still runs there.
- **Breaking (behaviour):** `DKNet.Svc.Transformation` `ValueFormatter.DateFormat` now defaults to
  `dd/MM/yyyy HH.mm.ss` (24-hour clock) instead of `dd/MM/yyyy hh.mm.ss`, which used the 12-hour clock with no AM/PM
  marker. Every `DateTime` and `DateTimeOffset` token rendered by the default formatter (`TransformOptions.Formatter`)
  changes for afternoon and evening values, so 14:30 prints `14.30.00` instead of `02.30.00`, and for 00:00–00:59,
  so 00:15 prints `00.15.00` instead of `12.15.00`. Morning values from 01:00 to 12:59 are unchanged. To keep the
  previous output, set `DateFormat = "dd/MM/yyyy hh.mm.ss"`, override it in a subclass, or plug in your own
  `IValueFormatter`.
- **Breaking (behaviour):** `DKNet.EfCore.Extensions` `SaveChangesWithConcurrencyHandlingAsync` no longer reports
  success for a write it dropped. When the concurrency handler keeps answering `RetrySaveChanges` and the retries
  exceed `IEfCoreExceptionHandler.MaxRetryCount` (default `3`), the method now rethrows the last
  `DbUpdateConcurrencyException`, with its original stack trace, instead of returning `0`. Every caller now sees
  it: `IRepositorySpec.SaveChangesAsync` throws; the SlimBus auto-save interceptor fails the request instead of
  returning the handler's success response for a change that was never persisted; and the `DKNet.AspCore.Extensions`
  `MapDeleteById` endpoints answer `409 Conflict` instead of `204 No Content` for a delete that was never
  persisted. `IgnoreChanges` still returns `0` and `RethrowException` still rethrows on the first conflict. Callers
  that relied on `0` for an exhausted conflict must now catch `DbUpdateConcurrencyException`.
- **Breaking, security-motivated:** `DKNet.Svc.PdfGenerators` no longer lets rendered HTML or Markdown make the
  server request internal hosts. Every request the page issues while rendering is now checked: a request to a
  loopback, unspecified, link-local (including `169.254.169.254` cloud metadata), private (RFC 1918), CGNAT or
  unique-local address — directly, through a host name that resolves to one, or in IPv4-mapped IPv6 form — is
  aborted, as is a host name that does not resolve. A scheme other than `http`, `https` or `data` is always
  aborted. Page JavaScript is now off. Previously an `<img>`, `<iframe>`, `<link>` or script in
  caller-supplied content made the PDF process fetch any URL it named, and an iframe could print the response into
  the PDF (SSRF). Migration: for content you fully trust, set `PdfGeneratorOptions.AllowPrivateNetworkRequests`
  to reach private hosts. The option is code-only and cannot be set from Markdown front matter. There is no
  opt-in for JavaScript: see the `EnableJavaScript` entry under [Removed](#removed).
- **Breaking, security-motivated:** `DKNet.Svc.BlobStorage.AwsS3` and `DKNet.Svc.BlobStorage.AzureStorage` folder
  operations now stop at the `/` boundary. An S3 folder `DeleteAsync` whose name is empty or `"/"` now throws
  `ArgumentException` (`ParamName` `blob`) and deletes nothing — previously it deleted every object in the bucket.
  An S3 folder `DeleteAsync`, and an S3 or Azure folder `ListItemsAsync` (and so `GetItemAsync`), for `reports` now
  match only `reports/…` — previously they also matched `reports.pdf`, `reports-archive/…` and the extension-less
  key `reports`. An empty or `"/"` folder list still lists the whole bucket/container. An Azure folder `DeleteAsync`
  now actually deletes the blobs under `reports/`, nested ones included — previously it returned `true` and kept
  every blob — and an Azure folder delete whose name is empty or `"/"` throws `ArgumentException` (`ParamName`
  `blob`) and deletes nothing. Migration: an extension-less file key (`README`, `reports`) defaults to `Directory`;
  delete, list or get it with `Type = BlobTypes.File`.
- **Breaking, security-motivated:** `DKNet.EfCore.DataAuthorization` now applies the data-owner query filter to
  EF Core inheritance hierarchies (TPH/TPT/TPC) whose root implements `IOwnedBy`: the filter is registered on the
  root and EF Core applies it to every derived type. Previously no type in such a hierarchy was filtered, so every
  caller could read every owner's rows. A hierarchy where `IOwnedBy` is implemented only below a root that does not
  implement it now throws `InvalidOperationException` at model build instead of silently leaving those rows
  unfiltered. Migration: implement `IOwnedBy` on the hierarchy root.
- **Breaking for audit-sink consumers:** `DKNet.EfCore.AuditLogs` now redacts a property carrying `[Encrypted]`
  (`DKNet.EfCore.Encryption.Attributes.EncryptedAttribute`) in the same way as `[SensitiveData]` — unconditionally,
  even alongside `[AuditLog]` on the same property — so a value encrypted at rest no longer reaches an audit
  publisher as plaintext. Matching is by attribute type name, not type identity, so any attribute of your own
  named `EncryptedAttribute` is redacted too. Separately, the error log written when an `IAuditLogPublisher`
  throws no longer serializes the failed batch's entries; it now names the publisher, the entity name(s), and the
  entry count instead. A consumer parsing entry values out of that publisher-failure log line must switch to the
  publisher's own retry/outbox path. See [DKNet.EfCore.AuditLogs](DKNet.EfCore.AuditLogs/index.md).
- Automatically composed `[RaisesEvent]` convention-form payloads now honour the project-wide
  `DtoGeneratorExclusions` MSBuild list (the same list `[GenerateDto]` DTOs already respect), so composed
  event payloads narrow in any project that configures it — unless overridden by a non-empty `Include`.
- Improved documentation organization and navigation
- Enhanced main README.md to be more concise and point to docs/
- **Breaking (binary only):** `EfCoreEncryptionSetup.AddEfCoreEncryption<T>()` now takes and returns
  `IServiceCollection` instead of the concrete `ServiceCollection`, so it is callable on `builder.Services`.
  Source-compatible for existing callers; pre-compiled assemblies referencing the old signature must be recompiled.
- **Breaking:** `DKNet.EfCore.Encryption`'s `UseColumnEncryption` now refuses every `[Encrypted]` placement it
  cannot encrypt, at model build, instead of skipping it silently. It throws `InvalidOperationException` naming the
  type and property when `[Encrypted]` is on a member of an EF Core complex type (table-split, nested, JSON-mapped
  or a complex collection) or on a complex property itself, or on a mapped member that is not a `string` (for
  example `int`, `byte[]`, an enum, or a navigation, owned ones included). Such values were previously stored in
  plaintext. To fix the startup error, move the field to an entity or owned type as a `string` property, or remove
  the attribute. Strings on entity and owned types are encrypted exactly as before, the primary-key/foreign-key
  refusal is unchanged, members EF Core does not map are still ignored, and no stored data changes.
- **Breaking:** `AddEncryptionServices()` no longer registers `IRsaEncryption` — it previously resolved to a new,
  throwaway random key pair on every DI resolution, so keys never survived across resolutions. Callers that need
  RSA must opt in explicitly with `services.AddRsaEncryption(privateKeyBase64)`, which registers `IRsaEncryption`
  as a singleton built from a caller-supplied key.
- **Breaking:** `AddEncryptionServices()` no longer registers `IAesGcmEncryption` or the obsolete `IAesEncryption`
  either — both were transients over a constructor that generates a fresh random key per instance. Every injection
  therefore got a different key, the key was persisted nowhere, and any ciphertext written through one resolution
  became permanently unreadable, silently. Callers must now opt in with
  `services.AddAesGcmEncryption(base64Key)` — a singleton `IAesGcmEncryption` over a plain Base64 128/192/256-bit
  key — or, for migration only, `services.AddAesEncryption(keyString)`, a singleton `IAesEncryption` over the
  combined Base64 `key:iv` value that `AesEncryption.Key` returns (that method is itself `[Obsolete]`). Both throw `ArgumentException` on a null, empty,
  or whitespace key. `AddEncryptionServices()` now registers only the keyless `IShaHashing` and `IHmacHashing`
  transients; `new AesGcmEncryption()` still generates an ephemeral key and stays valid for data that never
  outlives the process.
- **Breaking:** `EndpointRegistrationOptions.EnableRequestValidation` and `EndpointRegistrationOptions.SystemAccountName`
  have been removed from `DKNet.AspCore.Extensions`, and `UseEndpointConfigs()` no longer stamps `RequestBase.ByUser`
  or applies FluentValidation auto-validation on its own. A consumer that had set either setting gets a compile
  failure; one relying on defaults loses automatic validation silently, and — because the stamping filter is gone —
  a caller-supplied `ByUser` — regardless of binding source (query, `[AsParameters]`, or JSON body) — now reaches
  the handler unchanged, so a host that does not re-add stamping via `ConfigureGroup` must treat `ByUser` as
  caller-influenced. Supply both
  through the new `EndpointRegistrationOptions.ConfigureGroup` callback instead. Versioning is now a switch
  (`EnableVersioning`, default `true`) and `IEndpointConfig.Version` is optional (defaults to `1`).
- **Breaking:** `DKNet.SlimBus.Extensions.RequestBase` — and its `[JsonIgnore] string? ByUser` property — has been
  removed. The package never populated it, and with `UseEndpointConfigs()` no longer stamping `ByUser` either (see the
  entry above), the base record carried nothing while still making the acting user look like a framework-supplied
  value. A request type that derived from it no longer compiles. Migration: drop the `: RequestBase` base, declare the
  acting-user property on the request itself, mark it with an `IContextualSource` attribute — for example
  `[FromClaim(ClaimTypes.Name)]` from `DKNet.AspCore.Extensions` — and register
  `services.AddContextualRequestPopulation()`, which stamps the property before validation and before the handler
  runs. See [DKNet.SlimBus.Extensions](DKNet.SlimBus.Extensions/index.md).
- **Breaking:** `AddDataOwnerProvider<TDbContext, TProvider>()` in `DKNet.EfCore.DataAuthorization` now constrains
  `TDbContext` to `DbContext, IDataOwnerDbContext`. This is source-breaking: a consumer whose `DbContext` does not
  implement `IDataOwnerDbContext` no longer compiles. Previously it compiled and silently lost row-level ownership
  isolation at runtime in Release builds. Migration: implement `IDataOwnerDbContext` (supply `AccessibleKeys`;
  override `IsUnrestrictedAccess` only for admin/system contexts) on the `DbContext` type you register — see the
  [Migration Guide](Migration-Guide.md#upgrading-dknetefcoredataauthorization-idataownerdbcontext-is-now-required).
- **Breaking (binary only, source-compatible):** `SpecRepoExtensions.ToListAsync`, `ModelSpecRepoExtensions.ToListAsync`
  and both `SpecRepoExtensions.ToKeysetPageAsync` overloads (`DKNet.EfCore.Specifications`) now return
  `Task<List<T>>` instead of `Task<IList<T>>`. Existing call sites compile unchanged; a precompiled assembly
  referencing the old return type must be recompiled.
- **Breaking (source):** `BlobServiceOptions.IncludedExtensions` (`DKNet.Svc.BlobStorage.Abstractions`) is now
  `IReadOnlyList<string>` instead of `IEnumerable<string>`. A caller assigning a lazy query to it no longer compiles.
- `EfCoreExceptionHandler` (`DKNet.EfCore.Extensions`) gained an optional `ILogger<EfCoreExceptionHandler>?`
  constructor parameter; parameterless construction still works.
- `NextSeqValue`/`NextSeqValueWithFormat` (`DKNet.EfCore.Extensions`) gained an optional `CancellationToken`.
- The page-size ceiling every generic list endpoint (`MapGetList`, `DKNet.AspCore.Extensions`) is subject to is now
  host-configurable and defaults to `1000`, replacing the hard-coded `private const MaxPageSize = 100` on
  `ListQueryRequest`. A consumer who upgrades and configures nothing therefore serves up to 1,000 rows per list
  request where 100 was previously the worst case. Bind the `DKNet:ListQuery:MaxPageSize` configuration key, or call
  `services.AddListQueryOptions(o => o.MaxPageSize = 100)`, to keep the old ceiling. The clamp semantics are
  unchanged: an oversized `pageSize` is still served trimmed to the ceiling, never rejected with a `400`. See
  [Page-size defaults and ceiling](DKNet.AspCore.Extensions/query-list-endpoints.md#page-size-defaults-and-ceiling).
- **Behaviour change on upgrade:** the page size a generic list endpoint (`MapGetList`,
  `DKNet.AspCore.Extensions`) serves when the caller asks for none is now `1000` instead of `20`, matching the
  ceiling. A consumer who upgrades and configures nothing therefore answers a bare list request with up to 1,000
  items where it previously answered with 20. Everything else about paging is unchanged: `MaxPageSize` still wins
  whenever it is lower than the default in force, an oversized explicit `pageSize` is still trimmed rather than
  rejected, and an absent or below-one `pageNumber` is still the first page. Set
  `DKNet:ListQuery:DefaultPageSize` to `20`, or call `services.AddListQueryOptions(o => o.DefaultPageSize = 20)`,
  to keep the old default. See
  [Page-size defaults and ceiling](DKNet.AspCore.Extensions/query-list-endpoints.md#page-size-defaults-and-ceiling).
- **Behaviour change on upgrade:** a generic list endpoint (`MapGetList`, `DKNet.AspCore.Extensions`) over records
  that carry audit timestamps (`IAuditedProperties`) now answers a bare request with the last **3 months** of
  activity instead of all history, and accepts two new query parameters — `fromDate` and `toDate` — that bound a
  listing by when a record was last active (either its `CreatedOn` or its `UpdatedOn` moment inside the bounds).
  A caller who names either bound replaces the default window entirely, open-ended on the side they leave out, so
  `fromDate=0001-01-01T00:00:00Z` asks for all history; a `fromDate` later than `toDate` is a `400`. The window is
  applied by the database, so it narrows `TotalItemCount` as well as the returned items, and a listed type with no
  audit timestamps ignores the bounds rather than rejecting them. The window length is the new
  `ListQueryOptions.DefaultActivityWindowMonths`: bind `DKNet:ListQuery:DefaultActivityWindowMonths`, or call
  `services.AddListQueryOptions(o => o.DefaultActivityWindowMonths = 0)`, to switch the default window off and keep
  today's unbounded listing. See
  [Default recent-activity window](DKNet.AspCore.Extensions/query-list-endpoints.md#default-recent-activity-window).
- **Breaking:** the standard error-response body (`DKNet.AspCore.Extensions`) no longer carries `Detail`, and its
  `errors` extension is now an `ErrorItem[]` (`{ message, code?, field? }`) instead of a flat message-string list —
  for every failure kind `Response()`/`Response<T>()` answer, whether or not `AddErrorResponses` is registered. `type` is now always the final response status'
  `HttpStatusCode` name (recomputed after a `StatusCode` callback runs) for all three failure kinds, and every
  body carries a `traceId`. A consumer parsing `errors` as strings, or `Detail` for the failure message, must read
  `errors[].message` instead. See the
  [Migration guide](Migration-Guide.md#dknetaspcoreextensions--one-error-response-body-and-the-helpers-that-bypassed-it-are-gone) and
  [One error-response setting](DKNet.AspCore.Extensions/shape-error-responses.md#one-error-response-setting).

### Removed
- **Breaking:** `DKNet.EfCore.Repos` and `DKNet.EfCore.Repos.Abstractions` packages, and the `Mapster.EFCore`
  central package entry they alone used. Use `DKNet.EfCore.Specifications` + `AddSpecRepo<TDbContext>()` instead —
  see the [Migration Guide](Migration-Guide.md#entity-framework-core-migration) and
  [`Migrating-Repos-To-Specifications.md`](EfCore/Migrating-Repos-To-Specifications.md).
- **Breaking:** `AsyncEnumerableExtensions.ToListAsync(this IAsyncEnumerable<T>)` (`DKNet.Fw.Extensions`). Use .NET
  10's `System.Linq.AsyncEnumerable.ToListAsync`, which also accepts a `CancellationToken`.
- **Breaking:** `Base65StringExtensions` (`DKNet.Svc.Encryption`), the misspelled duplicate of
  `Base64StringExtensions`. Use `Base64StringExtensions`.
- **Breaking, security-motivated:** `IAesEncryption`, `AesEncryption`, and `AddAesEncryption` (`DKNet.Svc.Encryption`).
  The cipher was AES-CBC with a fixed IV embedded in the key, so identical plaintexts always produced identical
  ciphertext. Migrate to `IAesGcmEncryption` / `AddAesGcmEncryption`; there is no automated conversion of existing
  ciphertext.
- **Breaking:** `EncryptionKeyProvider` abstract class (`DKNet.EfCore.Encryption`). Implement
  `IEncryptionKeyProvider` directly — the abstract class re-declared the interface's only member with no shared
  implementation.
- **Breaking:** `IShaHashing` and `IHmacHashing` (`DKNet.Svc.Encryption`) no longer extend `IDisposable` — both were
  stateless wrappers over static hashing calls, and `Dispose()` did nothing.
- **Breaking:** `HmacHashing.VerifySha256`/`VerifySha512` (`DKNet.Svc.Encryption`) lost their `ignoreCase`
  parameter — it was read but could not change the result, since hex decoding is already case-insensitive.
- **Breaking:** `IRepositorySpec.DeleteRange<TEntity>` (`DKNet.EfCore.Specifications`). Use `BulkDeleteAsync`.
- **Breaking:** `ISpecification<TEntity>.OrderByQueries`/`.OrderByDescendingQueries`, and the equivalent properties
  on `Specification<TEntity>` (`DKNet.EfCore.Specifications`). Ordering is now a single declared-sequence model.
  **An `ISpecification<TEntity>` implementation that does not derive from `Specification<TEntity>` is no longer
  supported**, and the legacy "all ascending clauses applied first, then all descending" fallback ordering is gone —
  that path produced different SQL than the declared-sequence path for the same specification.
- `IdempotencyDistributedCacheStore` (`DKNet.AspCore.Idempotency`), the `IDistributedCache`-backed store whose
  check-then-act reservation was never atomic. Not a breaking change: the type was `internal` and no public
  registration selected it. The parameterless `AddIdempotentKey()` overload that used to default to it is **not**
  removed — it now registers the atomic in-process store described under [Added](#added).
- **Breaking:** `EnumExtensions.GetEumInfos<T>()`/`GetEumInfo()` (`DKNet.Fw.Extensions`) renamed to
  `GetEnumInfos<T>()`/`GetEnumInfo()` — the old names were a typo.
- **Breaking:** `ToProblemDetails(this IResultBase, HttpStatusCode)`, `ToProblemDetails(this ModelStateDictionary)`,
  and `Response(this IResultBase/IResult<T>, ErrorResponseOptions?, …)` (`DKNet.AspCore.Extensions`) — none of them
  read a host's registered error-response setting. `ToProblemDetails(this IResultBase, ErrorResponseOptions?)` is
  now `internal` for the same reason. Use `Response()`/`Response<T>()`, the only public path onto the standard
  body: they resolve the registered `ErrorResponseOptions` from the container on their own, so an endpoint no
  longer needs to name it. See the
  [Migration guide](Migration-Guide.md#dknetaspcoreextensions--one-error-response-body-and-the-helpers-that-bypassed-it-are-gone).
- **Breaking:** `ContextualPopulationOptions` and its `SystemAccountFallback` knob (`DKNet.AspCore.Extensions`)
  are gone, and `AddContextualRequestPopulation()` no longer takes a configure delegate. A declared contextual
  member the registered resolvers cannot resolve now always holds its type's default — there is no built-in
  substitute value. Migrate by registering your own `IContextualValueResolver` **before**
  `AddContextualRequestPopulation()` — but note that `CanResolve` keys on the declaration's attribute type, and
  population consults only the first matching resolver, so registering one ahead of the built-in
  `ClaimValueResolver`/`RequestHeaderValueResolver` **replaces** it entirely for every member declaring that
  attribute, not only the ones missing a value. Your resolver must perform the built-in lookup itself
  (`httpContext.User.FindFirst(claimType)?.Value ?? "system-account"`, or the header equivalent) before
  substituting, or it silently overrides every caller who *does* have the claim or header. See
  [DKNet.AspCore.Extensions](DKNet.AspCore.Extensions/index.md).
- **Breaking, security-motivated:** `PdfGeneratorOptions.EnableJavaScript`, and the never-raised event contract
  `IConversionEvents`, `AsyncConversionEventHandler<TEventArgs>`, `MarkdownEventArgs`, `TemplateModelEventArgs` and
  `PdfEventArgs` (`DKNet.Svc.PdfGenerators`). No conversion path runs JavaScript any more, in any frame — main
  page, `srcdoc`, `data:` and cross-site iframes, inline event handlers, header/footer templates, and raw
  `<script>` in Markdown: Chromium is launched with `--blink-settings=scriptEnabled=false` and every page also
  turns scripts off. `PdfGenerator` never implemented `IConversionEvents` or fired `HtmlConverting`,
  `TemplateModelCreating` or `TempPdfCreated`, so a subscriber never received a callback. Neither has a
  replacement. Migration: pre-render content that needs a script to build itself (charts, client-side
  templating) to static HTML before you pass it to `PdfGenerator`; delete references to the event types, change
  the Markdown or HTML before the call, and post-process the PDF through the path the call returns.

### Fixed
- `DKNet.Svc.BlobStorage.Local` and `DKNet.Svc.BlobStorage.AwsS3` now save atomically when `Overwrite = false`
  (DRK-2643). Both adapters used to check for the blob and then write it, so concurrent saves of one new name could
  all succeed and the last write won. Now exactly one save succeeds and the stored content is that caller's payload.
  Every other caller gets the adapter's existing `InvalidOperationException`, the same guarantee the Azure adapter
  already gave. Exception types and messages are unchanged.
  - **S3:** the existence check before `PutObject` is gone. A no-overwrite put now sends `If-None-Match: *`, and a
    `412 Precondition Failed` (or `409 ConditionalRequestConflict`) becomes the existing `InvalidOperationException`.
    An S3-compatible backend must honour `If-None-Match: *`. A backend that ignores the header overwrites an existing
    object even on a single save, and one that rejects it fails every `Overwrite = false` save. AWS S3 and MinIO
    honour it.
  - **Local:** a name with no extension (which defaults to `BlobTypes.Directory`) that already exists as a file is now
    rejected with `InvalidOperationException("File already existed")` when `Overwrite = false`. Before, the existence
    check missed the file and the save silently overwrote it. The S3 and Azure adapters already rejected it.
  - **Local:** a failed or cancelled save no longer leaves a partial file. The payload is written to a temp file in the
    target folder and moved into place, so the path stays as it was: absent, or holding the old content. Before, a
    failed `Overwrite = false` save left a truncated file that blocked every retry with "File already existed".
- `DKNet.AspCore.Idempotency` no longer records a failed request as a processed one (DRK-2637). The endpoint
  filter decides what to cache before the handler's result executes. A result that sets its status only when it
  executes — the `ErrorResponseResult` that `Result.Fail(..).Response()` returns, or any other `IResult` that is
  neither an `IStatusCodeHttpResult` nor an `EmptyHttpResult` — used to be stored as a processed `200 "{}"`, so a
  same-key retry got `409` or, under `CachedResult`, a fake `200`. Such a result is now not recorded. When it
  executes with a status of 400 or more, its in-flight reservation is released before the response is sent, so an
  immediate retry runs the handler again; below 400 the reservation is kept until it expires. A `Results<…>` union
  is unwrapped first, so the result inside it decides the status and the cached body. Under `CachedResult` a replay
  now returns the original status, `Content-Type` and body. Every result falls into one of four classes. A result
  known to write no body (`Ok()`, `Created()`, `Accepted()`, `NoContent()`, `StatusCode(..)`, the body-less error
  results, `Result.Ok().Response()`, a `void` handler, or a value result whose value is `null`) is stored without a
  body and replayed with its status only; before, the replay carried a serialized copy of the result object, and a
  `204` replay failed with `500`. `Text`, `Content`, UTF-8 content results and a handler that returns a bare
  `string` replay their raw text; before, they replayed JSON. A value is still replayed as JSON, now with the
  result's own `Content-Type` (for example a custom media type passed to `TypedResults.Json`). Any other result,
  such as `TypedResults.ServerSentEvents(..)`, is not cached: a same-key retry gets the in-flight `409` instead of
  an empty `200`.
- `DKNet.EfCore.AuditLogs` and `DKNet.EfCore.Events` now publish each row change once when a hook's `BeforeSaveAsync`
  starts a nested `SaveChangesAsync` on the same `DbContext` (DRK-2695). The nested save also writes the outer save's
  still-pending entities, so both save levels saw them, and one insert, update or delete published its audit entry and
  its `[RaisesEvent]` declared event twice, in either hook registration order. The nested level's copy is kept,
  because that save wrote the row. Events queued with `AddEvent` were already published once and are unchanged, and
  so is the hook contract every other hook sees. See [DKNet.EfCore.AuditLogs](DKNet.EfCore.AuditLogs/index.md) and
  [DKNet.EfCore.Events](DKNet.EfCore.Events/index.md).
- `DKNet.Svc.BlobStorage.AzureStorage` now stores the caller's `ContentType` when it saves a blob (DRK-2486). The
  adapter used to drop it and Azure stored every blob as `application/octet-stream`, so `GetAsync` and
  `ListItemsAsync` returned that instead of what was saved. Both `SaveAsync` overloads now send `ContentType` as the
  blob's `Content-Type` header, the same as the S3 and Local adapters. A null, empty or whitespace `ContentType`
  sends no header, so Azure keeps its `application/octet-stream` default. Overwrite and conflict behaviour is
  unchanged: a save with `Overwrite = false` onto an existing blob still fails with `409 BlobAlreadyExists`.
- `DKNet.EfCore.Extensions` no longer reuses a cached model built without a global model builder (DRK-1969).
  EF Core caches one model per internal service provider, and the builders registered with
  `AddGlobalModelBuilder<T>()` (for example `DataOwnerAuthQuery`, registered by `AddDataOwnerProvider`) were not
  part of that provider's identity. A context built before the registration therefore left a model without the
  builder in the cache, and every later context with the same options reused it — the data-owner filter failed
  open and rows of other owners were visible. The model cache key now includes the registered builders, so a
  context gets every builder registered when it resolves its model — also when its options instance was built
  before the registration (see the DRK-1970 entry under **Security**).
- `DKNet.EfCore.AuditLogs` no longer publishes audit entries for a save that never completed (DRK-1964). When a
  `SaveChangesAsync` was cancelled, failed with a `DbUpdateException`, or a later hook threw, the entries it had
  captured stayed pending and were published by the next successful save on the same `DbContext`. Each save now
  starts by dropping any pending entry of its own `DbContext`, so a save publishes only its own entries.
- `DKNet.EfCore.DtoGenerator` no longer generates a DTO that fails to compile, or that silently binds a
  property to the wrong type, when a property type's simple name does not resolve to it in the generated file
  (DRK-1905). That happened for a nested type (an enum declared inside the entity, `Order.Priority` — CS0246);
  for a name two property types share (`Billing.Status` and `Shipping.Status` — CS0104); for a name that
  another namespace in scope also declares, whether imported for another property or by one of the project's
  own `global using` directives such as the ImplicitUsings `System` (`Domain.Action` next to `System.Action`
  — CS0104); and for a name that the DTO's enclosing namespace declares as a different type, which the
  property used to bind to silently. A nested type is now written with its containing type
  (`Order.Priority`), and any of these names is written fully qualified (`global::Domain.Action`), at every
  depth — array element, `Nullable<T>` and generic argument. The same rule applies to the payload records
  `[RaisesEvent]` generates, which share this emission path. Output is unchanged for every DTO and payload
  record whose property types already resolved to the right type.
- Enumerating a `ToPageEnumerable` result (`DKNet.EfCore.Specifications`) a second time, or again after breaking
  out of an `await foreach` early, now starts from the first row (DRK-1906). The paging cursor was stored on the
  enumerable instead of per enumeration, so a second full pass returned zero rows and a pass after an early
  `break` resumed at the next page, skipping the rest of the interrupted page. Single-pass enumeration and
  cancellation are unchanged. No public API change.
- A generated CRUD action route for a `[CrudAction]` member that takes no parameters no longer requires a
  request body (DRK-1436). `DKNet.SlimBus.Generators` now picks the mapper by the action method's parameter
  count: a parameterless action is registered with the new
  `DKNet.AspCore.Extensions` mapper `MapParameterlessActionById<TCommand, TKey, TResponse>(endpoint, httpMethod)`,
  which binds the target id from the route and nothing from the body, so a caller that sends no body and no
  `Content-Type` at all is dispatched instead of rejected with `400`. A body sent anyway is still accepted and
  ignored — an existing caller posting `{}` keeps working — and the published OpenAPI operation for such a
  route declares no `requestBody`. An action that takes parameters is unchanged: it still maps through
  `MapActionById` and still requires its body.
- The EF Core auto-save `DbContext` type registry (`DKNet.SlimBus.Extensions`) was a static set shared by every
  service provider in the process, so providers built concurrently could throw
  `InvalidOperationException: Operations that change non-concurrent collections must have exclusive access` out of
  `AddSlimBusEfCoreInterceptor<TDbContext>()`, and one provider's auto-save could reach for a `DbContext` type only
  another provider had registered. The registry now lives in the `IServiceCollection` — one registration per
  `TDbContext`, deduplicated, resolved from the request's own provider — so providers no longer share it. No
  public API change.
- `DKNet.EfCore.DtoGenerator` and `DKNet.SlimBus.Generators` now emit attribute arguments as valid C# literals
  when carrying an entity's attributes onto generated code. Previously a `float` argument was emitted
  without its `f` suffix, a non-finite `double` (`NaN`, positive/negative infinity) as a bare
  `NaN`/`Infinity` word rather than `double.NaN`/`double.PositiveInfinity`/`double.NegativeInfinity`, a `'` or
  `\` `char` without an escape, and a string containing a backslash without escaping it — each produced
  generated code that did not compile. Finite `double` emission is unchanged (an unsuffixed decimal literal
  already is a `double`).
- `[RaisesEvent]` convention-form composed payloads no longer pull a navigation/complex-type property into the
  record when a non-empty `Include` names it — `Include` narrowed the entity's *own* scalar properties but was
  silently reusing the property as-is when it named a navigation, shipping every property of the referenced type.
  Navigation properties are now omitted unconditionally, matching `Exclude`/no-filter behaviour.
- `[GenerateDto]`'s `Exclude`/`Include` and `[RaisesEvent]`'s narrowing `params` argument, when written as
  `new[] { nameof(...) }` (a classic array-initializer, as opposed to the `[nameof(...)]` collection-expression
  form), previously resolved to an empty filter and silently kept the named property instead of dropping/narrowing
  it. This is now resolved like every other form: an affected `[GenerateDto]` DTO narrows as declared, and an
  affected `[RaisesEvent]` narrowing list both narrows the raise condition and changes the composed event name
  (e.g. `OrderUpdatedEvent` → `OrderStatusUpdatedEvent`) — re-check any declaration using this exact array syntax.
- Data seeding (`IDataSeedingConfiguration`, `DKNet.EfCore.Extensions`) compared entities by reference equality, so
  every seed row was re-inserted on every application start. Comparison is now by primary key; existing databases
  that accumulated duplicate seed rows are not cleaned up automatically.
- `DisableHooks()` (`DKNet.EfCore.Hooks`) suppressed hooks process-wide via a static dictionary keyed by `DbContext`
  type name, so one request's `using (db.DisableHooks())` silently disabled audit logging, event dispatch, and
  owner stamping for every concurrent request against that `DbContext` type. Suppression is now scoped to the
  logical call context via `AsyncLocal`.
- `TransformerService` (`DKNet.Svc.Transformation`) cached token values on the instance keyed only by token text, so
  a second `Transform`/`TransformAsync` call on the same instance with different parameters returned the first
  call's values. The cache is now local to each call.
- Azure `ListItemsAsync` (`DKNet.Svc.BlobStorage.AzureStorage`) returned the searched-for prefix as every item's
  name instead of the item's own name, so a folder listing came back with every result sharing one name —
  including through `BlobService.GetItemAsync`.
- S3 `ListItemsAsync` (`DKNet.Svc.BlobStorage.AwsS3`) never read `IsTruncated`/`NextContinuationToken`, so any
  prefix with more than 1,000 objects silently dropped the rest; it also classified a 0-byte or 1-byte file as a
  directory. Listing now paginates fully and classifies by key shape, not size.
- `LocalBlobService`'s relative-path computation (`DKNet.Svc.BlobStorage.Local`) used `string.Replace` against the
  root folder name, which strips every occurrence — a file under a subfolder that happens to repeat the root
  folder's name resolved to the wrong relative path. Now uses `Path.GetRelativePath`.
- `TableExistsAsync` (`DKNet.EfCore.Relational.Helpers`) treated any `DbException` from a probe query as "table
  does not exist", so a permissions failure or timeout silently reported `false`. It now queries
  `INFORMATION_SCHEMA.TABLES` directly and lets infrastructure errors propagate.
- `EfCoreExceptionHandler` (`DKNet.EfCore.Extensions`) decided retryability by matching EF Core's English exception
  text; it now inspects `exception.Entries`, which retries a slightly broader set of concurrency conflicts.
- `TypeExtractor`'s fluent API (`DKNet.Fw.Extensions`) mutated shared predicate state, so branching one extractor
  (e.g. `var abstracts = e.Abstract(); var concretes = e.NotAbstract();` off the same instance) made both branches
  empty. Each fluent call now returns an independent extractor.
- `DateTimeExtensions.LastDayOfMonth` (`DKNet.Fw.Extensions`) reconstructed the `DateTime` and hardcoded
  `DateTimeKind.Local`, silently converting a UTC input to Local and dropping sub-millisecond precision. It now
  shifts the date with `AddDays`, preserving `Kind` and full precision.
- `EnumExtensions.GetEnumInfos`/`GetEnumInfo` (`DKNet.Fw.Extensions`) filtered the enum backing field by assuming an
  `int` backing type, so a `byte`- or `long`-backed enum leaked a spurious `value__` entry into the results.
- `GetEntityKeyValues` (`DKNet.EfCore.Extensions`) read primary-key values via `PropertyInfo!.GetValue(...)`, which
  threw for shadow properties and backing-field-only keys — reached from audit logging. It now reads through EF's
  `CurrentValues`, with no reflection and no crash case.
- Idempotency schema migration (`DKNet.AspCore.Idempotency.Relational`) now runs once at application startup via a
  hosted service instead of on the first incoming request; the per-request check remains as a defensive fallback.

### Security
- A model cached before a global model builder was registered is no longer reused (DRK-1970)
  (`DKNet.EfCore.Extensions`, `DKNet.EfCore.DataAuthorization`). EF Core cached one model per options shape and ran
  the builders added through `AddGlobalModelBuilder<T>()` only when it built that model, so a context created before
  `AddDataOwnerProvider` ran could leave every later context of the same shape without the data-owner filter.
  `UseAutoConfigModel` now adds the set of registered global model builders to EF's model cache key, so the next
  context builds a model that applies the new builder; registering the same type again keeps the cached model. A
  consumer `ReplaceService<IModelCacheKeyFactory, …>()` replaces this key, so its own key must also change when a
  global model builder is registered.
- List-endpoint `filter`/`orderBy` field names no longer grow process-wide caches without bound (CWE-400)
  (`DKNet.EfCore.Specifications`, `DKNet.AspCore.Extensions`). `ToPascalCase` memoized every raw input it saw, and
  `ResolvePropertyType` stored every miss and every casing of a real property as its own entry, so any caller could
  grow both with unique field names. `ToPascalCase` now keeps no cache; `ResolvePropertyType` caches only resolved
  properties, one entry per case-insensitive path. An undefined numeric filter operation (`?filter=name:999:x`) is
  now rejected too: `ListFilter.TryParse` returns `false` (a 400 at the list endpoint, instead of a 500), and
  `TryBuildPredicate` returns `false` and `DynamicAnd`/`DynamicOr` skip the condition instead of throwing
  `NotSupportedException`.
- Fixed `IRsaEncryption` resolving to an unmanaged, silently discarded random key pair per resolution
  (DKNet.Svc.Encryption).
- Fixed `IAesGcmEncryption` and `IAesEncryption` resolving to a random, never-persisted key per resolution, which
  made every value they encrypted unrecoverable (DKNet.Svc.Encryption).
- `DKNet.EfCore.DataAuthorization` now fails closed when a `DbContext` does not implement `IDataOwnerDbContext`.
  `DataOwnerAuthQuery.HasQueryFilter` previously guarded that case with `Debug.Fail(...)` and returned `null`;
  `Debug.Fail` is compiled out in Release, and a `null` filter means "apply nothing", so in Release builds every
  `IOwnedBy` entity was left with no ownership filter and every caller could read every owner's rows — a complete
  row-level isolation bypass. It now throws `InvalidOperationException` at model-build time, and the tightened
  `AddDataOwnerProvider` constraint (see **Changed**) stops the mistake at compile time.
- `IAesGcmEncryption`'s `Encrypt`/`Decrypt` overloads that take a `base64Key` now compare it against the instance's
  own key with `CryptographicOperations.FixedTimeEquals` instead of a plain equality check, so a wrong key is
  rejected in constant time regardless of how much of it was right. One behaviour consequence: a base64 string that
  decodes to the same bytes as the instance's key is now accepted even if the two strings differ textually.

## [2024.12.0] - 2024-12-XX

### Added
- Complete framework redesign with Domain-Driven Design principles
- Onion Architecture implementation across all components
- SlimBus template for rapid API development with CQRS patterns
- Comprehensive Entity Framework Core extensions
- Repository pattern with specifications support
- Domain event handling and dispatching
- Data authorization and tenant-aware filtering
- Blob storage abstractions for Azure, AWS S3, and local storage
- Comprehensive testing strategy with 99% coverage goals
- .NET 10.0 support across all packages with C# 14 language features

### Core Framework (DKNet.Fw.Extensions)
- Added comprehensive extension methods for types, properties, and enums
- Async enumerable extensions with full support
- Property utilities for dynamic access and manipulation
- Type checking and conversion utilities
- Enhanced error handling patterns

### Entity Framework Core Extensions
- **DKNet.EfCore.Abstractions**: Core interfaces and base classes
- **DKNet.EfCore.Extensions**: EF Core functionality enhancements
- **DKNet.EfCore.Repos**: Repository pattern implementations
- **DKNet.EfCore.Repos.Abstractions**: Repository interface definitions
- **DKNet.EfCore.Hooks**: Entity lifecycle hooks and interceptors
- **DKNet.EfCore.Events**: Domain event handling system
- **DKNet.EfCore.DataAuthorization**: Row-level security and filtering
- **DKNet.EfCore.Specifications**: Specification pattern for queries

### Messaging & CQRS
- **DKNet.SlimBus.Extensions**: SlimMessageBus integration for EF Core
- Command and query handler patterns
- Event-driven architecture support
- Message bus integration with domain events

### Service Layer
- **DKNet.Svc.BlobStorage.Abstractions**: File storage service interfaces
- **DKNet.Svc.BlobStorage.AzureStorage**: Azure Blob Storage implementation
- **DKNet.Svc.BlobStorage.AwsS3**: AWS S3 storage implementation
- **DKNet.Svc.BlobStorage.Local**: Local file system storage
- **DKNet.Svc.Transformation**: Data transformation utilities

### Templates
- **SlimBus.ApiEndpoints**: Complete API template with:
  - Minimal API endpoints with versioning
  - CQRS pattern implementation
  - Domain-driven design structure
  - Entity Framework Core integration
  - Authentication and authorization
  - Testing examples with TestContainers
  - Docker support and deployment configurations

### Infrastructure
- **.NET Aspire integration**: Service discovery and orchestration
- **Comprehensive CI/CD**: GitHub Actions workflows
- **Code quality**: SonarCloud, CodeQL, and Codecov integration
- **Package management**: Centralized version management
- **Documentation**: Auto-generated API docs and GitHub Pages

### Testing
- **99% code coverage** targets for core libraries
- **TestContainers** integration for reliable integration tests
- **Shouldly** assertions throughout test suite
- **Architecture tests** to enforce design constraints
- **Performance benchmarking** capabilities

## Package Version History

### Core Packages
- `DKNet.Fw.Extensions`: 1.0.0+ (Core framework extensions)
- `DKNet.RandomCreator`: 1.0.0+ (Random data generation utilities)

### Entity Framework Core Packages
- `DKNet.EfCore.Abstractions`: 1.0.0+
- `DKNet.EfCore.Extensions`: 1.0.0+
- `DKNet.EfCore.Repos`: 1.0.0+
- `DKNet.EfCore.Repos.Abstractions`: 1.0.0+
- `DKNet.EfCore.Hooks`: 1.0.0+
- `DKNet.EfCore.Events`: 1.0.0+
- `DKNet.EfCore.DataAuthorization`: 1.0.0+
- `DKNet.EfCore.Specifications`: 1.0.0+
- `DKNet.EfCore.Relational.Helpers`: 1.0.0+

### Messaging Packages
- `DKNet.SlimBus.Extensions`: 1.0.0+

### Service Packages
- `DKNet.Svc.BlobStorage.Abstractions`: 1.0.0+
- `DKNet.Svc.BlobStorage.AzureStorage`: 1.0.0+
- `DKNet.Svc.BlobStorage.AwsS3`: 1.0.0+
- `DKNet.Svc.BlobStorage.Local`: 1.0.0+
- `DKNet.Svc.Transformation`: 1.0.0+

### Aspire Packages
- `Aspire.Hosting.ServiceBus`: 1.0.0+

## Breaking Changes

### From Legacy to 2024.12.0
This represents a complete rewrite of the framework with focus on:

1. **Architecture**: Migration to Domain-Driven Design and Onion Architecture
2. **Technology**: Upgrade to .NET 10.0 with C# 14 language features
3. **Patterns**: Introduction of CQRS, Event Sourcing, and Repository patterns
4. **Testing**: Comprehensive test coverage with modern testing approaches
5. **Documentation**: Complete documentation overhaul with practical examples

### Migration Path
For existing users of legacy DKNet packages:

1. **Review New Architecture**: Understand DDD and Onion Architecture principles
2. **Use Templates**: Start with SlimBus template for new projects
3. **Gradual Migration**: Replace components incrementally
4. **Follow Examples**: Use provided examples and recipes for implementation
5. **Testing Strategy**: Adopt new testing patterns with TestContainers

## Security Updates

All packages include security enhancements:
- Secure defaults for all configurations
- Input validation and sanitization
- Protection against common vulnerabilities
- Regular dependency updates
- Security scanning in CI/CD pipeline

## Performance Improvements

- Optimized Entity Framework Core queries
- Efficient domain event dispatching
- Minimal allocations in hot paths
- Async/await patterns throughout
- Lazy loading and caching strategies

---

## Individual Package Changelogs

For detailed package-specific changes, see:

### Core
- [DKNet.Fw.Extensions Changelog](https://github.com/baoduy/DKNet/blob/main/src/Core/DKNet.Fw.Extensions/CHANGELOG.md)

### Entity Framework Core
- [DKNet.EfCore.Abstractions Changelog](https://github.com/baoduy/DKNet/blob/main/src/EfCore/DKNet.EfCore.Abstractions/CHANGELOG.md)
- [DKNet.EfCore.Extensions Changelog](https://github.com/baoduy/DKNet/blob/main/src/EfCore/DKNet.EfCore.Extensions/CHANGELOG.md)
- [DKNet.EfCore.Repos Changelog](https://github.com/baoduy/DKNet/blob/main/src/EfCore/DKNet.EfCore.Repos/CHANGELOG.md)
- [DKNet.EfCore.Hooks Changelog](https://github.com/baoduy/DKNet/blob/main/src/EfCore/DKNet.EfCore.Hooks/CHANGELOG.md)

### Messaging
- [DKNet.SlimBus.Extensions Changelog](https://github.com/baoduy/DKNet/blob/main/src/SlimBus/DKNet.SlimBus.Extensions/CHANGELOG.md)

### Services
- [DKNet.Svc.BlobStorage.Abstractions Changelog](https://github.com/baoduy/DKNet/blob/main/src/Services/DKNet.Svc.BlobStorage.Abstractions/CHANGELOG.md)
- [DKNet.Svc.BlobStorage.AzureStorage Changelog](https://github.com/baoduy/DKNet/blob/main/src/Services/DKNet.Svc.BlobStorage.AzureStorage/CHANGELOG.md)
- [DKNet.Svc.BlobStorage.AwsS3 Changelog](https://github.com/baoduy/DKNet/blob/main/src/Services/DKNet.Svc.BlobStorage.AwsS3/CHANGELOG.md)
- [DKNet.Svc.BlobStorage.Local Changelog](https://github.com/baoduy/DKNet/blob/main/src/Services/DKNet.Svc.BlobStorage.Local/CHANGELOG.md)

---

> 📝 **Note**: This consolidated changelog provides an overview of the entire framework. For detailed, package-specific changes, please refer to the individual package changelogs linked above.