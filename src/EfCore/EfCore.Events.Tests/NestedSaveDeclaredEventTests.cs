using DKNet.EfCore.Abstractions.Events;
using DKNet.EfCore.Extensions.Snapshots;
using Mapster;
using MapsterMapper;
using Microsoft.Data.Sqlite;

namespace EfCore.Events.Tests;

/// <summary>
///     DRK-2640 (DKNET-HOOK-003) reproduction: a nested <c>SaveChangesAsync</c> on the same DbContext, made from a
///     hook that runs before <c>EventHook.AfterSaveAsync</c>, must not erase the outer save's <c>[RaisesEvent]</c>
///     declared events.
/// </summary>
public class NestedSaveDeclaredEventTests
{
    #region Methods

    [Fact]
    public async Task NestedSaveFromAfterSave_KeepsOuterSaveDeclaredEvent()
    {
        // Arrange: the nesting hook is registered before the event hook, so its AfterSaveAsync runs first.
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        TypeAdapterConfig.GlobalSettings.Default.MapToConstructor(true);

        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TypeAdapterConfig.GlobalSettings)
            .AddScoped<IMapper, ServiceMapper>()
            .AddDbContextWithHook<DddContext>(o => o.UseSqlite(connection).UseAutoConfigModel())
            .AddHook<DddContext, NestingOrderSaveHook>()
            .AddEventPublisher<DddContext, CountingEventPublisher>()
            .BuildServiceProvider();

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DddContext>();
        await db.Database.EnsureCreatedAsync();
        var publisher = scope.ServiceProvider.GetServices<IEventPublisher>()
            .OfType<CountingEventPublisher>().Single();

        // Act
        db.Set<Order>().Add(new Order("Outer Pte Ltd", "Pending", string.Empty, "verify"));
        await db.SaveChangesAsync();

        // Assert
        scope.ServiceProvider.GetRequiredKeyedService<NestingOrderSaveHook>(typeof(DddContext).FullName).Nested.ShouldBeTrue();
        var placed = publisher.Published.OfType<OrderPlacedEvent>().ToList();
        placed.Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        placed.Count(e => e.CompanyName == "Nested Pte Ltd").ShouldBe(1);
        placed.Count.ShouldBe(2);
    }

    // DRK-2695: a hook's BeforeSave starts a nested save on the same DbContext. The nested save also writes the
    // still-pending outer order, so both save levels see it; its declared event must still be published once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedSaveFromBeforeSave_PublishesOuterCreatedEventOnce(bool nestingHookFirst)
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(nestingHookFirst);
        harness.Db.Set<Order>().Add(new Order("Outer Pte Ltd", "Pending", string.Empty, "verify"));
        harness.Nesting.Mode = NestedOrderSaveMode.Hooked;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        var placed = harness.Publisher.Published.OfType<OrderPlacedEvent>().ToList();
        placed.Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        placed.Count(e => e.CompanyName == "Nested Pte Ltd").ShouldBe(1);
        placed.Count.ShouldBe(2);
        harness.Publisher.Published.OfType<OrderRecordedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
    }

    // DRK-2695 D3/D5/D9: the narrowed Status rule, the unnarrowed update rule and the AddEvent-queued event each
    // reach the publisher once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedSaveFromBeforeSave_PublishesOuterUpdatedEventsOnce(bool nestingHookFirst)
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(nestingHookFirst);
        var outer = await harness.AddSavedOrderAsync();
        outer.ChangeStatus("Shipped");
        harness.Nesting.Mode = NestedOrderSaveMode.Hooked;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        var published = harness.Publisher.Published;
        published.OfType<OrderStatusChangedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd" && e.Status == "Shipped").ShouldBe(1);
        published.OfType<OrderChangedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        published.OfType<OrderStatusNotifiedEvent>().Count(e => e.OrderId == outer.Id && e.Status == "Shipped").ShouldBe(1);
        published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Nested Pte Ltd").ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedSaveFromBeforeSave_PublishesOuterDeletedEventOnce(bool nestingHookFirst)
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(nestingHookFirst);
        var outer = await harness.AddSavedOrderAsync();
        harness.Db.Set<Order>().Remove(outer);
        harness.Nesting.Mode = NestedOrderSaveMode.Hooked;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderCancelledEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        harness.Publisher.Published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Nested Pte Ltd").ShouldBe(1);
    }

    // DRK-2695 R3/D7: a nested save that fails published nothing, so the outer save still publishes once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedSaveFromBeforeSaveFails_OuterSaveStillPublishesCreatedEventOnce(bool nestingHookFirst)
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(nestingHookFirst);
        harness.Db.Set<Order>().Add(new Order("Outer Pte Ltd", "Pending", string.Empty, "verify"));
        harness.Nesting.Mode = NestedOrderSaveMode.Failing;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Nesting.NestedFailed.ShouldBeTrue();
        harness.Publisher.Published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
    }

    // DRK-2695 R1: a nested save with hooks disabled publishes nothing, so the outer save still publishes the
    // order that nested save wrote.
    [Fact]
    public async Task NestedSaveFromBeforeSaveWithHooksDisabled_OuterSaveStillPublishesCreatedEventOnce()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(true);
        harness.Db.Set<Order>().Add(new Order("Outer Pte Ltd", "Pending", string.Empty, "verify"));
        harness.Nesting.Mode = NestedOrderSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
    }

    // DRK-2695 R4/D6: two independent saves of the same instance, no nesting, raise one event each.
    [Fact]
    public async Task SequentialSavesOfSameInstance_PublishOneDeclaredEventEach()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(true);
        var outer = new Order("Outer Pte Ltd", "Pending", string.Empty, "verify");
        harness.Db.Set<Order>().Add(outer);
        await harness.Db.SaveChangesAsync();

        // Act
        outer.UpdateDeliveryNote("Leave at door");
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        harness.Publisher.Published.OfType<OrderChangedEvent>().Count(e => e.DeliveryNote == "Leave at door").ShouldBe(1);
    }

    #endregion
}

/// <summary>How <see cref="BeforeSaveNestingOrderHook" /> runs its one nested save.</summary>
public enum NestedOrderSaveMode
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
///     DRK-2695 harness: a SQLite <see cref="DddContext" /> with <see cref="BeforeSaveNestingOrderHook" /> registered
///     before or after the event hook, and a counting publisher.
/// </summary>
public sealed class BeforeSaveNestingOrderHarness : IAsyncDisposable
{
    #region Fields

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _root;
    private readonly AsyncServiceScope _scope;

    #endregion

    #region Constructors

    private BeforeSaveNestingOrderHarness(SqliteConnection connection, ServiceProvider root)
    {
        _connection = connection;
        _root = root;
        _scope = root.CreateAsyncScope();
        Db = _scope.ServiceProvider.GetRequiredService<DddContext>();
        Publisher = _scope.ServiceProvider.GetServices<IEventPublisher>().OfType<CountingEventPublisher>().Single();
        Nesting = _scope.ServiceProvider.GetRequiredKeyedService<BeforeSaveNestingOrderHook>(typeof(DddContext).FullName);
    }

    #endregion

    #region Properties

    public DddContext Db { get; }

    public BeforeSaveNestingOrderHook Nesting { get; }

    public CountingEventPublisher Publisher { get; }

    #endregion

    #region Methods

    public static async Task<BeforeSaveNestingOrderHarness> CreateAsync(bool nestingHookFirst)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        TypeAdapterConfig.GlobalSettings.Default.MapToConstructor(true);

        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TypeAdapterConfig.GlobalSettings)
            .AddScoped<IMapper, ServiceMapper>()
            .AddDbContextWithHook<DddContext>(o => o.UseSqlite(connection).UseAutoConfigModel());
        if (nestingHookFirst) services.AddHook<DddContext, BeforeSaveNestingOrderHook>();
        services.AddEventPublisher<DddContext, CountingEventPublisher>();
        if (!nestingHookFirst) services.AddHook<DddContext, BeforeSaveNestingOrderHook>();

        var harness = new BeforeSaveNestingOrderHarness(connection, services.BuildServiceProvider());
        await harness.Db.Database.EnsureCreatedAsync();
        return harness;
    }

    /// <summary>Adds and saves one "Outer Pte Ltd" order, then forgets the events that save published.</summary>
    public async Task<Order> AddSavedOrderAsync()
    {
        var order = new Order("Outer Pte Ltd", "Pending", string.Empty, "verify");
        Db.Set<Order>().Add(order);
        await Db.SaveChangesAsync();
        Publisher.Published.Clear();
        return order;
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _root.DisposeAsync();
        await _connection.DisposeAsync();
    }

    #endregion
}

/// <summary>
///     From the first <see cref="BeforeSaveAsync" /> pass after <see cref="Mode" /> is set, adds one "Nested Pte Ltd"
///     <see cref="Order" /> and saves the same DbContext once; the outer order is still pending, so that nested save
///     writes it too.
/// </summary>
public sealed class BeforeSaveNestingOrderHook : HookAsync
{
    #region Fields

    private bool _inNestedSave;
    private bool _nested;

    #endregion

    #region Properties

    public NestedOrderSaveMode Mode { get; set; }

    public bool NestedFailed { get; private set; }

    #endregion

    #region Methods

    public override async Task BeforeSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        if (_inNestedSave && Mode == NestedOrderSaveMode.Failing)
            throw new InvalidOperationException("nested save failed");
        if (Mode == NestedOrderSaveMode.None || _nested) return;

        _nested = true;
        context.DbContext.Set<Order>().Add(new Order("Nested Pte Ltd", "Pending", string.Empty, "verify"));

        _inNestedSave = true;
        try
        {
            if (Mode == NestedOrderSaveMode.HooksDisabled)
            {
                using (context.DbContext.DisableHooks())
                    context.DbContext.SaveChanges();
            }
            else
            {
                await context.DbContext.SaveChangesAsync(cancellationToken);
            }
        }
        catch (InvalidOperationException) when (Mode == NestedOrderSaveMode.Failing)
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
///     From its first <see cref="AfterSaveAsync" /> pass, adds one "Nested Pte Ltd" <see cref="Order" /> and saves
///     the same DbContext once; the nested save runs the whole hook pipeline again on the same scoped hook instances.
/// </summary>
public sealed class NestingOrderSaveHook : HookAsync
{
    #region Properties

    public bool Nested { get; private set; }

    #endregion

    #region Methods

    public override async Task AfterSaveAsync(SnapshotContext context, CancellationToken cancellationToken = default)
    {
        if (Nested) return;

        Nested = true;
        context.DbContext.Set<Order>().Add(new Order("Nested Pte Ltd", "Pending", string.Empty, "verify"));
        await context.DbContext.SaveChangesAsync(cancellationToken);
    }

    #endregion
}
