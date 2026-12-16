// Reproduction for DRK-2640 (DKNET-HOOK-003): a nested SaveChangesAsync on the same DbContext, made from a hook
// that runs before EfCoreAuditHook.AfterSaveAsync, must not erase the outer save's pending audit entries. Both the
// outer entity's entry and the nested entity's entry reach the publisher, each exactly once.

using DKNet.EfCore.AuditLogs;
using DKNet.EfCore.Extensions.Snapshots;
using DKNet.EfCore.Hooks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace EfCore.AuditLogs.Tests;

public class NestedSaveAuditLogTests
{
    #region Methods

    [Fact]
    public async Task NestedSaveFromAfterSave_KeepsOuterSaveAuditEntry()
    {
        // Arrange: the nesting hook is registered before the audit hook, so its AfterSaveAsync runs first.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextWithHook<TestAuditDbContext>((_, options) =>
            options.UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), $"audit_nested_save_{Guid.NewGuid():N}.db")}"));
        services.AddHook<TestAuditDbContext, NestingAuditSaveHook>();
        services.AddEfCoreAuditLogs<TestAuditDbContext, TestPublisher>();

        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestAuditDbContext>();
        var publisher = scope.ServiceProvider.GetAuditLogPublishers<TestAuditDbContext>()
            .OfType<TestPublisher>().First();
        await db.Database.EnsureCreatedAsync();

        var outer = new TestAuditEntity { Name = "Outer", Age = 1, IsActive = true, Balance = 1m };
        outer.SetCreatedOn("creator");

        // Act
        db.Add(outer);
        await db.SaveChangesAsync();

        // Assert
        var nestedId = scope.ServiceProvider.GetRequiredKeyedService<NestingAuditSaveHook>(typeof(TestAuditDbContext).FullName).NestedId;
        nestedId.ShouldNotBeNull();
        var published = publisher.Received.Where(e => e.EntityName == "TestAuditEntity").ToList();
        published.Count(e => Equals(e.Keys["Id"], outer.Id)).ShouldBe(1);
        published.Count(e => Equals(e.Keys["Id"], nestedId.Value)).ShouldBe(1);
        published.Count.ShouldBe(2);
    }

    // DRK-2695: a hook's BeforeSave starts a nested save on the same DbContext. The nested save also writes the
    // still-pending outer entity, so both save levels see it; its row change must still be published exactly once.
    [Theory]
    [InlineData(true, AuditLogAction.Created)]
    [InlineData(false, AuditLogAction.Created)]
    [InlineData(true, AuditLogAction.Updated)]
    [InlineData(false, AuditLogAction.Updated)]
    [InlineData(true, AuditLogAction.Deleted)]
    [InlineData(false, AuditLogAction.Deleted)]
    public async Task NestedSaveFromBeforeSave_PublishesOuterAuditEntryOnce(bool nestingHookFirst, AuditLogAction action)
    {
        // Arrange
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(nestingHookFirst);
        var outer = await harness.PrepareOuterAsync(action);
        harness.Publisher.Reset();
        harness.Nesting.Mode = NestedSaveMode.Hooked;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        var nestedId = harness.Nesting.NestedId.ShouldNotBeNull();
        var published = harness.Publisher.Received.ToList();
        published.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == action).ShouldBe(1);
        published.Count(e => Equals(e.Keys["Id"], nestedId) && e.Action == AuditLogAction.Created).ShouldBe(1);
        published.Count.ShouldBe(2);
        harness.Publisher.Calls.ShouldBe(1);
    }

    // DRK-2695 R3/D7: a nested save that fails published nothing, so the outer save still publishes its entity once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedSaveFromBeforeSaveFails_OuterSaveStillPublishesOuterEntryOnce(bool nestingHookFirst)
    {
        // Arrange
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(nestingHookFirst);
        var outer = await harness.PrepareOuterAsync(AuditLogAction.Created);
        harness.Nesting.Mode = NestedSaveMode.Failing;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Nesting.NestedFailed.ShouldBeTrue();
        harness.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == AuditLogAction.Created).ShouldBe(1);
    }

    // DRK-2695 R1: a nested save with hooks disabled publishes nothing, so the outer save still publishes the
    // entity that nested save wrote.
    [Fact]
    public async Task NestedSaveFromBeforeSaveWithHooksDisabled_OuterSaveStillPublishesOuterEntryOnce()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(true);
        var outer = await harness.PrepareOuterAsync(AuditLogAction.Created);
        harness.Nesting.Mode = NestedSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Nesting.NestedId.ShouldNotBeNull();
        harness.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == AuditLogAction.Created).ShouldBe(1);
    }

    // DRK-2695 R4/D6: two independent saves of the same instance, no nesting, publish one entry each.
    [Fact]
    public async Task SequentialSavesOfSameInstance_PublishOneEntryEach()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(true);
        var outer = await harness.PrepareOuterAsync(AuditLogAction.Updated);

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        var published = harness.Publisher.Received.Where(e => Equals(e.Keys["Id"], outer.Id)).ToList();
        published.Count(e => e.Action == AuditLogAction.Created).ShouldBe(1);
        published.Count(e => e.Action == AuditLogAction.Updated).ShouldBe(1);
        published.Count.ShouldBe(2);
    }

    #endregion
}

/// <summary>How <see cref="BeforeSaveNestingAuditHook" /> runs its one nested save.</summary>
public enum NestedSaveMode
{
    /// <summary>No nested save.</summary>
    None,

    /// <summary><c>SaveChangesAsync</c> with hooks running.</summary>
    Hooked,

    /// <summary>Sync <c>SaveChanges</c> inside <c>DisableHooks()</c>: no hook runs.</summary>
    HooksDisabled,

    /// <summary><c>SaveChangesAsync</c> that a hook fails at its BeforeSave pass; the error is swallowed.</summary>
    Failing
}

/// <summary>
///     DRK-2695 harness: a SQLite <see cref="TestAuditDbContext" /> with <see cref="BeforeSaveNestingAuditHook" />
///     registered before or after the audit hook, and a counting publisher.
/// </summary>
public sealed class BeforeSaveNestingHarness : IAsyncDisposable
{
    #region Fields

    private readonly ServiceProvider _root;
    private readonly AsyncServiceScope _scope;

    #endregion

    #region Constructors

    private BeforeSaveNestingHarness(ServiceProvider root)
    {
        _root = root;
        _scope = root.CreateAsyncScope();
        Db = _scope.ServiceProvider.GetRequiredService<TestAuditDbContext>();
        Publisher = _scope.ServiceProvider.GetAuditLogPublishers<TestAuditDbContext>().OfType<CallCountingAuditPublisher>().First();
        Nesting = _scope.ServiceProvider.GetRequiredKeyedService<BeforeSaveNestingAuditHook>(typeof(TestAuditDbContext).FullName);
    }

    #endregion

    #region Properties

    public TestAuditDbContext Db { get; }

    public BeforeSaveNestingAuditHook Nesting { get; }

    public CallCountingAuditPublisher Publisher { get; }

    #endregion

    #region Methods

    public static async Task<BeforeSaveNestingHarness> CreateAsync(bool nestingHookFirst)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextWithHook<TestAuditDbContext>((_, options) =>
            options.UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), $"audit_before_nested_{Guid.NewGuid():N}.db")}"));
        if (nestingHookFirst) services.AddHook<TestAuditDbContext, BeforeSaveNestingAuditHook>();
        services.AddEfCoreAuditLogs<TestAuditDbContext, CallCountingAuditPublisher>();
        if (!nestingHookFirst) services.AddHook<TestAuditDbContext, BeforeSaveNestingAuditHook>();

        var harness = new BeforeSaveNestingHarness(services.BuildServiceProvider());
        await harness.Db.Database.EnsureCreatedAsync();
        return harness;
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _root.DisposeAsync();
    }

    /// <summary>
    ///     Leaves one "Outer" entity pending with the given change. Updated and Deleted first add it in a save of its
    ///     own (one Created entry), so only the change under test is pending afterwards.
    /// </summary>
    public async Task<TestAuditEntity> PrepareOuterAsync(AuditLogAction action)
    {
        var outer = new TestAuditEntity { Name = "Outer", Age = 1, IsActive = true, Balance = 1m };
        outer.SetCreatedOn("creator");
        Db.Add(outer);
        if (action == AuditLogAction.Created) return outer;

        await Db.SaveChangesAsync();
        if (action == AuditLogAction.Updated) outer.UpdateProfile("updater", "changed");
        else Db.Remove(outer);
        return outer;
    }

    #endregion
}

/// <summary>Records every published entry and counts <see cref="PublishAsync" /> calls.</summary>
public sealed class CallCountingAuditPublisher : IAuditLogPublisher
{
    #region Properties

    public int Calls { get; private set; }

    public List<AuditLogEntry> Received { get; } = [];

    #endregion

    #region Methods

    public void Reset()
    {
        Calls = 0;
        Received.Clear();
    }

    public Task PublishAsync(IEnumerable<AuditLogEntry> logs, CancellationToken cancellationToken = default)
    {
        Calls++;
        Received.AddRange(logs);
        return Task.CompletedTask;
    }

    #endregion
}

/// <summary>
///     From the first <see cref="BeforeSaveAsync" /> pass after <see cref="Mode" /> is set, adds one audited "Nested"
///     entity and saves the same DbContext once; the outer entity is still pending, so that nested save writes it too.
/// </summary>
public sealed class BeforeSaveNestingAuditHook : HookAsync
{
    #region Fields

    private bool _inNestedSave;

    #endregion

    #region Properties

    public NestedSaveMode Mode { get; set; }

    public Guid? NestedId { get; private set; }

    public bool NestedFailed { get; private set; }

    #endregion

    #region Methods

    public override async Task BeforeSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        if (_inNestedSave && Mode == NestedSaveMode.Failing)
            throw new InvalidOperationException("nested save failed");
        if (Mode == NestedSaveMode.None || NestedId is not null) return;

        var nested = new TestAuditEntity { Name = "Nested", Age = 2, IsActive = true, Balance = 2m };
        nested.SetCreatedOn("creator");
        NestedId = nested.Id;
        context.DbContext.Add(nested);

        _inNestedSave = true;
        try
        {
            if (Mode == NestedSaveMode.HooksDisabled)
            {
                using (context.DbContext.DisableHooks())
                    context.DbContext.SaveChanges();
            }
            else
            {
                await context.DbContext.SaveChangesAsync(cancellationToken);
            }
        }
        catch (InvalidOperationException) when (Mode == NestedSaveMode.Failing)
        {
            NestedFailed = true;
        }
        finally
        {
            _inNestedSave = false;
        }
    }

    #endregion
}

/// <summary>
///     From its first <see cref="AfterSaveAsync" /> pass, adds one audited "Nested" entity and saves the same
///     DbContext once; the nested save runs the whole hook pipeline again on the same scoped hook instances.
/// </summary>
public sealed class NestingAuditSaveHook : HookAsync
{
    #region Properties

    public Guid? NestedId { get; private set; }

    #endregion

    #region Methods

    public override async Task AfterSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        if (NestedId is not null) return;

        var nested = new TestAuditEntity { Name = "Nested", Age = 2, IsActive = true, Balance = 2m };
        nested.SetCreatedOn("creator");
        NestedId = nested.Id;
        context.DbContext.Add(nested);
        await context.DbContext.SaveChangesAsync(cancellationToken);
    }

    #endregion
}
