// DRK-2695 test fake, compiled into EfCore.AuditLogs.Tests and linked into EfCore.Events.Tests.

using DKNet.EfCore.Extensions.Snapshots;
using DKNet.EfCore.Hooks;

namespace EfCore.AuditLogs.Tests;

/// <summary>
///     Runs <see cref="Next" /> once, from the next BeforeSave pass, then clears it. With <see cref="ThenSync" /> set, it
///     waits for <see cref="Next" /> and runs <see cref="ThenSync" /> on its own synchronous frame, as a non-async hook
///     would, so what that step leaves on the async flow reaches the hooks after it.
/// </summary>
public sealed class ScriptedBeforeSaveHook : HookAsync
{
    #region Properties

    public Func<SnapshotContext, Task>? Next { get; set; }

    public Action<SnapshotContext>? ThenSync { get; set; }

    #endregion

    #region Methods

    public override Task BeforeSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        var step = Next;
        var then = ThenSync;
        Next = null;
        ThenSync = null;
        if (then is null) return step?.Invoke(context) ?? Task.CompletedTask;

        step?.Invoke(context).GetAwaiter().GetResult();
        then(context);
        return Task.CompletedTask;
    }

    #endregion
}
