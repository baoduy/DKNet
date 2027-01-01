using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using DKNet.EfCore.Extensions.Snapshots;
using Microsoft.EntityFrameworkCore;

namespace DKNet.EfCore.Shared;

/// <summary>
///     The nested-save bookkeeping a publishing hook needs to publish each row change once: which entities the hook
///     published and when, and which save is in flight. This file is the single copy: it is compiled into
///     <c>DKNet.EfCore.Events</c> and <c>DKNet.EfCore.AuditLogs</c> as a linked source, and each hook holds one instance.
/// </summary>
internal sealed class NestedSaveTracker
{
    #region Fields

    // When this hook last published for an entity, keyed by reference. Weak, so a mark never keeps an entity alive.
    // A mark counts only inside a save that started before it (IsWrittenByNestedSave).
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

    /// <summary>
    ///     True when a save nested inside this one already wrote the entry's row and the hook published it: the row
    ///     is no longer pending (Unchanged, or Detached after a delete) and the hook marked the entity after this save
    ///     started. A mark made before this save started belongs to an earlier, independent save and never counts, so
    ///     a mark stops counting once the outermost save around the nested save that made it ends.
    /// </summary>
    /// <param name="entry">The snapshot entry captured by the enclosing save.</param>
    /// <param name="saveStartedAt">
    ///     The mark count when this save started; 0 on the first save the hook follows, which starts before the hook
    ///     can subscribe.
    /// </param>
    /// <returns><c>true</c> when the enclosing save must skip the entry.</returns>
    public bool IsWrittenByNestedSave(SnapshotEntityEntry entry, long saveStartedAt) =>
        entry.Entry.State is EntityState.Unchanged or EntityState.Detached &&
        _published.TryGetValue(entry.Entity, out var markedAt) && markedAt.Value > saveStartedAt;

    /// <summary>
    ///     Subscribes once per DbContext to its save events and returns when the current save started. A hook is
    ///     first resolved inside its first save, after that save's <c>SavingChanges</c> fired, so the first save
    ///     reports 0 and accepts any mark: the hook made none on this DbContext before it.
    /// </summary>
    /// <param name="db">The DbContext being saved.</param>
    /// <returns>The mark count when the current save started.</returns>
    public long FollowSaves(DbContext db)
    {
        if (_followed.TryAdd(db, db))
        {
            db.SavingChanges += (_, _) => _currentSave.Value = new SaveFrame(Interlocked.Read(ref _clock), _currentSave.Value);
            db.SavedChanges += (_, _) => _currentSave.Value = _currentSave.Value?.Outer;
            db.SaveChangesFailed += (_, _) => _currentSave.Value = _currentSave.Value?.Outer;
        }

        return _currentSave.Value?.StartedAt ?? 0;
    }

    /// <summary>
    ///     Marks the entities a save just published, all with one new mark count; the clock advances even when
    ///     <paramref name="entities" /> is empty.
    /// </summary>
    /// <param name="entities">The entities just published.</param>
    /// <returns>The marked entities, compared by reference, so the hook can drop them from its pending saves.</returns>
    public HashSet<object> Mark(IEnumerable<object> entities)
    {
        var markedAt = new StrongBox<long>(Interlocked.Increment(ref _clock));
        var marked = new HashSet<object>(entities, ReferenceEqualityComparer.Instance);
        foreach (var entity in marked) _published.AddOrUpdate(entity, markedAt);
        return marked;
    }

    #endregion

    /// <summary>A save in flight: when it started and the save it is nested in.</summary>
    /// <param name="StartedAt">
    ///     The mark count when the save started: every mark above it was made inside the save.
    /// </param>
    /// <param name="Outer">The enclosing save in flight, or <c>null</c>.</param>
    private sealed record SaveFrame(long StartedAt, SaveFrame? Outer);
}
