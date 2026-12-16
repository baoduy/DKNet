using System.Runtime.CompilerServices;
using DKNet.EfCore.Extensions.Snapshots;
using DKNet.EfCore.Hooks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DKNet.EfCore.AuditLogs.Internals;

/// <summary>
///     Builds one audit entry per changed entity at BeforeSave and publishes it at AfterSave.
/// </summary>
/// <remarks>
///     Each row change is published once, even when a hook saves the same DbContext again from its BeforeSave: that
///     nested save also writes the outer save's still-pending entities, so both save levels see them. The nested
///     level's entry is kept, because that save wrote the row. An entity it published is dropped from the outer
///     level's pending entries (this hook ran first), or skipped by the outer level's BeforeSave (the nesting hook
///     ran first).
/// </remarks>
internal sealed class EfCoreAuditHook(
    IServiceProvider serviceProvider,
    IOptions<AuditLogOptions> option,
    ILogger<EfCoreAuditHook> logger,
    ICurrentUserProvider? currentUserProvider = null) : HookAsync
{
    #region Fields

    // Keyed by the save's own SnapshotContext, not the DbContext: a nested save on the same DbContext gets its own
    // SnapshotContext, so it cannot overwrite or consume the outer save's pending entries. An entry whose save
    // never reached AfterSaveAsync (cancelled, failed) is collected with its SnapshotContext.
    private readonly ConditionalWeakTable<SnapshotContext, List<(SnapshotEntityEntry Entry, AuditLogEntry Log)>> _cache = new();

    // When this hook last published an entry for an entity, keyed by reference. Weak, so a mark never keeps an entity
    // alive. A mark counts only inside a save that started before it (IsWrittenByNestedSave).
    private readonly ConditionalWeakTable<object, StrongBox<long>> _published = new();

    // The innermost save in flight on this async flow. DbContext.SavingChanges sets it inside EF's async
    // SaveChangesAsync, so EF's own method exit restores the enclosing save's frame on every path, a throw included.
    // SavedChanges/SaveChangesFailed pop it for a synchronous save.
    private readonly AsyncLocal<SaveFrame?> _currentSave = new();

    // The DbContexts whose save events this hook follows.
    private readonly ConditionalWeakTable<DbContext, DbContext> _followed = new();

    // Counts publish marks; a save records the count when it starts.
    private long _clock;

    #endregion

    #region Methods

    public override async Task AfterSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        await base.AfterSaveAsync(context, cancellationToken);

        if (!_cache.TryGetValue(context, out var logs)) return;

        _cache.Remove(context);

        // Empty when a nested save already published every entity this save captured.
        if (logs.Count == 0) return;

        await PublishLogsAsync(context.DbContext, logs.ConvertAll(l => l.Log), cancellationToken);
        MarkPublished(logs.ConvertAll(l => l.Entry.Entity));
    }

    public override Task BeforeSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        var saveStartedAt = FollowSaves(context.DbContext);
        var entries = context.Entities.Where(e => !IsWrittenByNestedSave(e, saveStartedAt)).ToList();
        StampCurrentUser(entries);

        var logs = entries
            .Where(e => e.OriginalState is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => (Entry: e, Log: e.Entry.BuildAuditLog(e.OriginalState, option.Value.Behaviour, option.Value.PropertyPolicy)))
            .Where(l => l.Log is not null)
            .Select(l => (l.Entry, l.Log!))
            .ToList();

        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation(
                "Found {Count} audit log entries in current save operation of DbContext {DbContextId}",
                logs.Count,
                context.DbContext.ContextId.InstanceId);

        if (logs is { Count: > 0 }) _cache.AddOrUpdate(context, logs);

        return base.BeforeSaveAsync(context, cancellationToken);
    }

    /// <summary>
    ///     Stamps <c>CreatedBy</c>/<c>CreatedOn</c> on every added entry and <c>UpdatedBy</c>/<c>UpdatedOn</c>
    ///     on every modified entry from the registered <see cref="ICurrentUserProvider" />, before the audit
    ///     log entries are captured below — so a published entry carries the same values the row was saved
    ///     with. No-op when no provider is registered or it returns null/empty.
    /// </summary>
    /// <param name="entries">The snapshot entries this save audits.</param>
    private void StampCurrentUser(IEnumerable<SnapshotEntityEntry> entries)
    {
        var currentUser = currentUserProvider?.GetCurrentUser();
        if (string.IsNullOrEmpty(currentUser)) return;

        foreach (var entry in entries)
            switch (entry.OriginalState)
            {
                case EntityState.Added:
                    AuditPropertyStamper.StampCreatedBy(entry, currentUser);
                    break;

                case EntityState.Modified:
                    AuditPropertyStamper.StampUpdatedBy(entry, currentUser);
                    break;
            }
    }

    /// <summary>
    ///     True when a save nested inside this one already wrote the entry's row and published its entry: the row
    ///     is no longer pending (Unchanged, or Detached after a delete) and this hook marked the entity after this save
    ///     started. A mark made before this save started belongs to an earlier, independent save and never counts, so
    ///     a mark stops counting once the outermost save around the nested save that made it ends.
    /// </summary>
    /// <param name="entry">The snapshot entry captured by the enclosing save.</param>
    /// <param name="saveStartedAt">
    ///     The mark count when this save started; 0 on the first save this hook follows, which starts before the hook
    ///     can subscribe.
    /// </param>
    private bool IsWrittenByNestedSave(SnapshotEntityEntry entry, long saveStartedAt) =>
        entry.Entry.State is EntityState.Unchanged or EntityState.Detached &&
        _published.TryGetValue(entry.Entity, out var markedAt) && markedAt.Value > saveStartedAt;

    /// <summary>
    ///     Subscribes once per DbContext to its save events and returns when the current save started. A hook is
    ///     first resolved inside its first save, after that save's <c>SavingChanges</c> fired, so the first save
    ///     reports 0 and accepts any mark: the hook made none on this DbContext before it.
    /// </summary>
    /// <param name="db">The DbContext being saved.</param>
    private long FollowSaves(DbContext db)
    {
        if (_followed.TryAdd(db, db))
        {
            db.SavingChanges += (_, _) => _currentSave.Value = new SaveFrame(_clock, _currentSave.Value);
            db.SavedChanges += (_, _) => _currentSave.Value = _currentSave.Value?.Outer;
            db.SaveChangesFailed += (_, _) => _currentSave.Value = _currentSave.Value?.Outer;
        }

        return _currentSave.Value?.StartedAt ?? 0;
    }

    /// <summary>
    ///     Marks the entities a save just published, and drops them from every save still pending on this hook: the
    ///     enclosing save captured them before this nested save wrote them.
    /// </summary>
    /// <param name="entities">The entities whose audit entries were just published.</param>
    private void MarkPublished(List<object> entities)
    {
        var markedAt = new StrongBox<long>(++_clock);
        var published = new HashSet<object>(entities, ReferenceEqualityComparer.Instance);
        foreach (var entity in published) _published.AddOrUpdate(entity, markedAt);
        foreach (var (_, pending) in _cache) pending.RemoveAll(p => published.Contains(p.Entry.Entity));
    }

    /// <summary>
    ///     Publishes the audit log entries captured for this save to every registered
    ///     <see cref="IAuditLogPublisher" /> keyed to the given <see cref="DbContext" /> type.
    /// </summary>
    /// <param name="context">The <see cref="DbContext" /> the entries were captured from.</param>
    /// <param name="logs">The audit log entries to publish.</param>
    /// <param name="cancellationToken">Cancellation token for the publish operation.</param>
    /// <remarks>
    ///     Called from <see cref="AfterSaveAsync" />, i.e. after the save has already committed — a
    ///     publisher failure here cannot and must not roll the write back. Each
    ///     <see cref="IAuditLogPublisher" /> is invoked inside its own try/catch: a failure is logged and
    ///     swallowed, and that publisher's audit entries are lost. This is an accepted trade-off (the write
    ///     already succeeded and cannot be undone), not a bug, but it means there is no recovery path for a
    ///     dropped audit entry. Consumers that need at-least-once delivery of audit logs cannot rely on this
    ///     hook; use a transactional outbox instead — persist the entries to an outbox table from
    ///     <see cref="BeforeSaveAsync" /> inside the same save transaction, and drain that table with a
    ///     separate dispatcher.
    /// </remarks>
    private async Task PublishLogsAsync(DbContext context, IReadOnlyCollection<AuditLogEntry> logs, CancellationToken cancellationToken)
    {
        var publishers = serviceProvider.GetKeyedServices<IAuditLogPublisher>(context.GetType().FullName).ToList();
        foreach (var publisher in publishers)
        {
            try
            {
                await publisher.PublishAsync(logs, cancellationToken);
            }
            catch (Exception ex)
            {
                if (!logger.IsEnabled(LogLevel.Error)) continue;

                var entityNames = string.Join(", ", logs.Select(l => l.EntityName).Distinct());
                logger.LogError(ex, "Audit log publishing failed for {Publisher}. Entity names: {EntityNames}. Entries count: {AuditLogEntriesCount}",
                    publisher.GetType().Name, entityNames, logs.Count);
            }
        }
    }

    #endregion

    /// <summary>A save in flight: when it started and the save it is nested in.</summary>
    /// <param name="StartedAt">
    ///     The mark count when the save started: every mark above it was made inside the save.
    /// </param>
    /// <param name="Outer">The enclosing save in flight, or <c>null</c>.</param>
    private sealed record SaveFrame(long StartedAt, SaveFrame? Outer);
}