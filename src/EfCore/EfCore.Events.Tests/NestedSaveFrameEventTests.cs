using DKNet.EfCore.Abstractions.Events;
using EfCore.AuditLogs.Tests;
using Mapster;
using MapsterMapper;
using Microsoft.Data.Sqlite;

namespace EfCore.Events.Tests;

/// <summary>
///     DRK-2695 / DRK-2696 B1: a publish mark counts only inside the save that encloses the nested save which made
///     it, whatever else that save's BeforeSave does, and a save that throws in BeforeSave leaves nothing behind.
/// </summary>
public class NestedSaveFrameEventTests
{
    #region Methods

    private static Order NewOrder(string company) => new(company, "Pending", string.Empty, "verify");

    [Fact]
    public async Task TwoHookedNestedSavesInOneBeforeSave_PublishOuterCreatedEventOnce()
    {
        // Arrange: the second nested save starts after the first one marked the outer order.
        await using var h = await FrameEventHarness.CreateAsync();
        h.Db.Set<Order>().Add(NewOrder("Outer Pte Ltd"));
        h.Script.Next = async c =>
        {
            c.DbContext.Set<Order>().Add(NewOrder("First Pte Ltd"));
            await c.DbContext.SaveChangesAsync();
            c.DbContext.Set<Order>().Add(NewOrder("Second Pte Ltd"));
            await c.DbContext.SaveChangesAsync();
        };

        // Act
        await h.Db.SaveChangesAsync();

        // Assert
        var placed = h.Publisher.Published.OfType<OrderPlacedEvent>().ToList();
        placed.Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        placed.Count.ShouldBe(3);
    }

    [Fact]
    public async Task HookedThenHooksDisabledNestedSaves_PublishOuterCreatedEventOnce()
    {
        // Arrange: the hooks-disabled saves after the hooked one, one failing, run on the hook's own synchronous
        // frame and must not hide the hooked save's mark.
        await using var h = await FrameEventHarness.CreateAsync();
        h.Db.Set<Order>().Add(NewOrder("Outer Pte Ltd"));
        h.Script.Next = c =>
        {
            c.DbContext.Set<Order>().Add(NewOrder("First Pte Ltd"));
            return c.DbContext.SaveChangesAsync();
        };
        h.Script.ThenSync = c =>
        {
            c.DbContext.Set<Order>().Add(NewOrder("Second Pte Ltd"));
            using (c.DbContext.DisableHooks()) c.DbContext.SaveChanges();
            var invalid = NewOrder(null!);
            c.DbContext.Set<Order>().Add(invalid);
            using (c.DbContext.DisableHooks()) Should.Throw<DbUpdateException>(() => c.DbContext.SaveChanges());
            c.DbContext.Entry(invalid).State = EntityState.Detached;
        };

        // Act
        await h.Db.SaveChangesAsync();

        // Assert
        h.Publisher.Published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
    }

    [Fact]
    public async Task SaveThatThrowsInBeforeSave_LaterNestedSavePublishesOuterCreatedEventOnce()
    {
        // Arrange: the first save throws from BeforeSave, so EF raises neither SavedChanges nor SaveChangesFailed.
        await using var h = await FrameEventHarness.CreateAsync();
        h.Db.Set<Order>().Add(NewOrder("Outer Pte Ltd"));
        h.Script.Next = _ => throw new InvalidOperationException("before save failed");
        await Should.ThrowAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
        h.Script.Next = c =>
        {
            c.DbContext.Set<Order>().Add(NewOrder("Nested Pte Ltd"));
            return c.DbContext.SaveChangesAsync();
        };

        // Act
        await h.Db.SaveChangesAsync();

        // Assert
        var placed = h.Publisher.Published.OfType<OrderPlacedEvent>().ToList();
        placed.Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
        placed.Count.ShouldBe(2);
    }

    #endregion

    private sealed class FrameEventHarness(SqliteConnection connection, ServiceProvider root, AsyncServiceScope scope)
        : IAsyncDisposable
    {
        public DddContext Db { get; } = scope.ServiceProvider.GetRequiredService<DddContext>();

        public CountingEventPublisher Publisher { get; } =
            scope.ServiceProvider.GetServices<IEventPublisher>().OfType<CountingEventPublisher>().Single();

        public ScriptedBeforeSaveHook Script { get; } =
            scope.ServiceProvider.GetRequiredKeyedService<ScriptedBeforeSaveHook>(typeof(DddContext).FullName);

        public static async Task<FrameEventHarness> CreateAsync()
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();
            TypeAdapterConfig.GlobalSettings.Default.MapToConstructor(true);
            var root = new ServiceCollection().AddLogging().AddSingleton(TypeAdapterConfig.GlobalSettings)
                .AddScoped<IMapper, ServiceMapper>()
                .AddDbContextWithHook<DddContext>(o => o.UseSqlite(connection).UseAutoConfigModel())
                .AddHook<DddContext, ScriptedBeforeSaveHook>()
                .AddEventPublisher<DddContext, CountingEventPublisher>()
                .BuildServiceProvider();
            var harness = new FrameEventHarness(connection, root, root.CreateAsyncScope());
            await harness.Db.Database.EnsureCreatedAsync();
            return harness;
        }

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            await root.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
