using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using DKNet.EfCore.Abstractions.Events;
using FluentResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DKNet.EfCore.Events.Internals;

/// <summary>
///     Publishes the events entities queued with <c>AddEvent</c> and the <c>[RaisesEvent]</c> declared events of
///     every changed entity, after the save.
/// </summary>
/// <remarks>
///     Each row change raises its declared events once, even when a hook saves the same DbContext again from its
///     BeforeSave: that nested save also writes the outer save's still-pending entities, so both save levels see them.
///     The nested level's events are kept, because that save wrote the row. An entity it raised events for is dropped
///     from the outer level's pending declared events (this hook ran first), or skipped by the outer level's
///     BeforeSave (the nesting hook ran first). Queued events are published once already: the first level to publish
///     them clears the entity's queue.
/// </remarks>
internal sealed class EventHook(
    IEnumerable<IEventPublisher> eventPublishers,
    IEnumerable<IMapper> mappers,
    ILogger<EventHook>? logger = null)
    : HookAsync
{
    #region Fields

    private static readonly ConcurrentDictionary<Type, RaisesEventAttribute[]> DeclaredEventCache = new();

    // Convention-form rules resolve their payload record by reflection (entity's assembly + namespace); cache
    // the result per (entity type, composed name) since that lookup is not free and the mapping never changes
    // at runtime.
    private static readonly ConcurrentDictionary<(Type EntityType, string ComposedName), Type?> ResolvedEventTypeCache = new();

    private readonly IMapper? _mapper = mappers.FirstOrDefault();
    // Keyed by the save's own SnapshotContext, not shared per hook instance: a nested save on the same DbContext gets
    // its own SnapshotContext, so it cannot clear or consume the outer save's declared events. A set whose save never
    // reached AfterSaveAsync (cancelled, failed) is collected with its SnapshotContext.
    private readonly ConditionalWeakTable<SnapshotContext, HashSet<(object Entity, Type EventType)>> _declaredEvents = new();

    // When this hook last published declared events for an entity, keyed by reference. Weak, so a mark never keeps an
    // entity alive. A mark counts only inside a save that started before it (IsWrittenByNestedSave).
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
    ///     Captures which declared (<c>[RaisesEvent]</c>) events qualify for this save, before the save
    ///     happens. Update narrowing (<see cref="RaisesEventAttribute.Properties" />) can only be evaluated
    ///     here: <c>EntityEntry.Property(...).IsModified</c> is meaningless once the save completes.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="cancellationToken"></param>
    public override Task BeforeSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        var declaredEvents = new HashSet<(object Entity, Type EventType)>();
        var saveStartedAt = FollowSaves(context.DbContext);

        foreach (var entry in context.Entities)
        {
            EventOperations? operation = entry.OriginalState switch
            {
                EntityState.Added => EventOperations.Created,
                EntityState.Modified => EventOperations.Updated,
                EntityState.Deleted => EventOperations.Deleted,
                _ => null,
            };

            if (operation is null || IsWrittenByNestedSave(entry, saveStartedAt)) continue;

            foreach (var rule in GetRaisesEventAttributes(entry.Entity.GetType()))
            {
                if (!rule.Operations.HasFlag(operation.Value)) continue;

                if (operation == EventOperations.Updated && rule.Properties.Count > 0 &&
                    !rule.Properties.Any(p => entry.Entry.Property(p).IsModified))
                    continue;

                // R5: two rules naming the same payload for the same operation raise it once
                // (HashSet dedups on the entity instance + event type).
                declaredEvents.Add((entry.Entity, ResolveEventType(entry.Entity.GetType(), rule)));
            }
        }

        _declaredEvents.AddOrUpdate(context, declaredEvents);
        return Task.CompletedTask;
    }

    /// <summary>
    ///     True when a save nested inside this one already wrote the entry's row and published its declared events: the row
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
    ///     Marks the entities whose declared events a save just published, and drops them from every save still
    ///     pending on this hook: the enclosing save captured them before this nested save wrote them.
    /// </summary>
    /// <param name="declaredEvents">The declared events just published.</param>
    private void MarkPublished(HashSet<(object Entity, Type EventType)> declaredEvents)
    {
        var markedAt = new StrongBox<long>(++_clock);
        var published = new HashSet<object>(declaredEvents.Select(d => d.Entity), ReferenceEqualityComparer.Instance);
        foreach (var entity in published) _published.AddOrUpdate(entity, markedAt);

        foreach (var (_, pending) in _declaredEvents) pending.RemoveWhere(p => published.Contains(p.Entity));
    }

    /// <summary>
    ///     Gets the <see cref="RaisesEventAttribute" /> declarations carried by the given entity type,
    ///     cached per <see cref="Type" /> so reflection only runs once for the lifetime of the process.
    /// </summary>
    private static RaisesEventAttribute[] GetRaisesEventAttributes(Type entityType) =>
        DeclaredEventCache.GetOrAdd(entityType,
            static t => t.GetCustomAttributes<RaisesEventAttribute>().ToArray());

    /// <summary>
    ///     Resolves the <see cref="Type" /> a <see cref="RaisesEventAttribute" /> rule raises: the declared
    ///     <see cref="RaisesEventAttribute.EventType" /> for the type-naming form, or the generated payload
    ///     record resolved by name (entity's own assembly + namespace) for the convention forms — composed by
    ///     <see cref="EventNameComposer" />, the same source the build-time generator uses, so the two can
    ///     never disagree.
    /// </summary>
    /// <exception cref="EventException">
    ///     The rule is a convention form and no generated payload record with the composed name exists in the
    ///     entity's namespace — never silently dropped.
    /// </exception>
    private static Type ResolveEventType(Type entityType, RaisesEventAttribute rule)
    {
        if (rule.EventType is not null)
            return rule.EventType;

        var composedName = EventNameComposer.Compose(entityType.Name, rule.Label, rule.Properties, (int)rule.Operations);
        var resolved = ResolvedEventTypeCache.GetOrAdd((entityType, composedName), static key =>
        {
            var (entity, name) = key;
            var qualifiedName = entity.Namespace is null ? name : $"{entity.Namespace}.{name}";
            return entity.Assembly.GetType(qualifiedName);
        });

        return resolved ?? throw new EventException(Result.Fail(
            $"Entity '{entityType.Name}' declares a [RaisesEvent] convention-form rule composing to '{composedName}', but no generated payload record named '{composedName}' was found in its namespace. Ensure DKNet.EfCore.DtoGenerator is referenced and the entity builds cleanly."));
    }

    /// <summary>
    ///     Run RunAfterSaveAsync Events and ignore the result even failed.
    /// </summary>
    /// <param name="context"></param>
    /// <param name="cancellationToken"></param>
    /// <remarks>
    ///     This runs after the save has already committed, so a publisher failure cannot roll the write
    ///     back — the transaction is done. By design, each <see cref="IEventPublisher" /> is invoked inside
    ///     its own try/catch: a failure is logged and swallowed, and that publisher's events are lost — the
    ///     write succeeds, the event never lands, and nothing downstream is notified. This is an accepted
    ///     trade-off, not a bug: an event publish failure must not undo a committed write, and once the
    ///     transaction is closed it cannot. Consumers that need at-least-once delivery cannot rely on this
    ///     hook; use a transactional outbox instead — write the events to an outbox table from
    ///     <see cref="BeforeSaveAsync" /> inside the same save transaction, and drain that table with a
    ///     separate dispatcher.
    /// </remarks>
    public override async Task AfterSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        if (logger is not null && logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("{Name}:AfterSaveAsync for {ContextId}", nameof(EventHook),
                context.DbContext.ContextId);

        var eventContext = new EventContext(context, _mapper);
        var events = eventContext.GetEvents().ToList();

        if (_declaredEvents.TryGetValue(context, out var declaredEvents))
            _declaredEvents.Remove(context);

        if (declaredEvents is { Count: > 0 })
        {
            if (_mapper is null)
                throw new EventException(Result.Fail(
                    $"Entity raised {declaredEvents.Count} declared event(s) via [RaisesEvent], which map the entity onto the event type and therefore require an IMapper registration. Register one to use declared domain events."));

            events.AddRange(declaredEvents.Select(d => _mapper.Map(d.Entity, d.Entity.GetType(), d.EventType)));
        }

        foreach (var publisher in eventPublishers)
        {
            try
            {
                await publisher.PublishAsync(events, cancellationToken);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "{Name}: publisher {Publisher} failed for {ContextId}",
                    nameof(EventHook), publisher.GetType().Name, context.DbContext.ContextId);
            }
        }

        if (declaredEvents is { Count: > 0 }) MarkPublished(declaredEvents);
        eventContext.ClearEvents();
    }

    #endregion

    /// <summary>A save in flight: when it started and the save it is nested in.</summary>
    /// <param name="StartedAt">
    ///     The mark count when the save started: every mark above it was made inside the save.
    /// </param>
    /// <param name="Outer">The enclosing save in flight, or <c>null</c>.</param>
    private sealed record SaveFrame(long StartedAt, SaveFrame? Outer);
}