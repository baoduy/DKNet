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
