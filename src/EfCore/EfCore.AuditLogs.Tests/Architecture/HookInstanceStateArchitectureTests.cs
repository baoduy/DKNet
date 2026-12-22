// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Author: DRUNK Coding Team
// File: HookInstanceStateArchitectureTests.cs
// Description: Tier-2 architecture rule — a SaveChanges hook must not keep per-save state in a mutable collection
//              field, because one scoped hook instance serves the outer save and every nested save on its DbContext.

using System.Collections.Concurrent;
using System.Reflection;
using DKNet.EfCore.AuditLogs;
using DKNet.EfCore.DataAuthorization;
using DKNet.EfCore.Hooks;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace EfCore.AuditLogs.Tests.Architecture;

/// <summary>
///     Hooks are registered scoped (<c>AddHook</c> → <c>AddKeyedScoped</c>), so the same instance runs for every
///     <c>SaveChangesAsync</c> on a <c>DbContext</c> in the DI scope — including a nested save that a hook, an
///     in-process event consumer or an audit publisher starts on the same context. <c>HookRunnerInterceptor</c>
///     gives each nesting level its own <c>HookContext</c>/<c>SnapshotContext</c>, but a hook that parks state in
///     an instance collection between <c>BeforeSaveAsync</c> and <c>AfterSaveAsync</c> shares that state across
///     levels: the nested save overwrites or clears it and the outer save's audit entries or declared events are
///     silently lost. Per-save state belongs on the <c>SnapshotContext</c>, or in a
///     <c>ConditionalWeakTable&lt;SnapshotContext, …&gt;</c> keyed by it.
///     <para>
///         Tier-2 rule (architecture-review DRK-2635, finding DRK-2640): <see cref="KnownViolations" /> is the
///         baseline of today's offenders. A new offender fails the build; fixing an offender must delete its
///         entry — the list only ever shrinks, and <see cref="KnownViolations_AreAllStillViolations" /> fails if
///         an entry goes stale.
///     </para>
/// </summary>
public sealed class HookInstanceStateArchitectureTests
{
    #region Fields

    /// <summary>
    ///     Today's offenders as <c>{FullTypeName}.{field}</c>. Only ever remove entries (fix tracked in DRK-2640);
    ///     never add one to make a new hook pass.
    /// </summary>
    private static readonly HashSet<string> KnownViolations =
    [
        "DKNet.EfCore.AuditLogs.Internals.EfCoreAuditHook._cache",
        "DKNet.EfCore.Events.Internals.EventHook._declaredEvents"
    ];

    /// <summary>Generic definitions of the mutable collections that can carry state from one save to the next.</summary>
    private static readonly HashSet<Type> MutableCollections =
    [
        typeof(List<>), typeof(Dictionary<,>), typeof(HashSet<>), typeof(SortedDictionary<,>), typeof(SortedSet<>),
        typeof(Queue<>), typeof(Stack<>), typeof(LinkedList<>), typeof(ConcurrentDictionary<,>),
        typeof(ConcurrentBag<>), typeof(ConcurrentQueue<>), typeof(ConcurrentStack<>)
    ];

    /// <summary>The DKNet packages that ship SaveChanges hooks.</summary>
    private static readonly Assembly[] ScannedAssemblies =
    [
        typeof(EfCoreAuditLogSetup).Assembly,
        typeof(EventSetup).Assembly,
        typeof(EfCoreDataAuthSetup).Assembly
    ];

    #endregion

    #region Methods

    private static IEnumerable<Type> HookTypes() =>
        ScannedAssemblies.SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IHookBaseAsync).IsAssignableFrom(t));

    private static IEnumerable<Type> SelfAndBaseTypes(Type type)
    {
        for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            yield return current;
    }

    private static bool IsMutableCollection(Type fieldType) =>
        fieldType.IsGenericType && MutableCollections.Contains(fieldType.GetGenericTypeDefinition());

    private static List<string> FindViolations() =>
    [
        .. from hook in HookTypes()
        from declaring in SelfAndBaseTypes(hook)
        from field in declaring.GetFields(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        where IsMutableCollection(field.FieldType)
        select $"{declaring.FullName}.{field.Name}"
    ];

    [Fact]
    public void SaveChangesHooks_MustNotHoldMutableCollectionsInInstanceFields()
    {
        var newViolations = FindViolations().Distinct().Where(v => !KnownViolations.Contains(v)).ToList();

        newViolations.ShouldBeEmpty(
            "A SaveChanges hook is resolved scoped, so one instance serves the outer save and every nested save on " +
            "the same DbContext. A mutable collection field that carries state from BeforeSaveAsync to " +
            "AfterSaveAsync is overwritten or cleared by the nested save, and the outer save's audit entries or " +
            "declared events vanish with no error. Keep per-save state on the SnapshotContext, or in a " +
            "ConditionalWeakTable<SnapshotContext, ...> keyed by it. Do not add the field to KnownViolations. " +
            "Offenders: " + string.Join(", ", newViolations));
    }

    [Fact]
    public void KnownViolations_AreAllStillViolations()
    {
        var stale = KnownViolations.Except(FindViolations()).ToList();

        stale.ShouldBeEmpty(
            "These KnownViolations entries no longer violate the rule — the baseline only shrinks, so delete them " +
            "to lock the fix in (DRK-2640). Stale entries: " + string.Join(", ", stale));
    }

    [Fact]
    public void Rule_ScansAtLeastOneHookPerPackage()
    {
        // Self-check: if a package stops shipping its hook (moved, renamed, split), the rule above would pass
        // vacuously for it and enforce nothing.
        foreach (var assembly in ScannedAssemblies)
            assembly.GetTypes()
                .Count(t => t is { IsClass: true, IsAbstract: false } && typeof(IHookBaseAsync).IsAssignableFrom(t))
                .ShouldBeGreaterThan(0,
                    $"{assembly.GetName().Name} no longer contains a concrete SaveChanges hook; point " +
                    "ScannedAssemblies at the assembly that now holds it.");
    }

    #endregion
}
