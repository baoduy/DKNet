// DRK-2695 / DRK-2696 B1: a publish mark counts only inside the save that encloses the nested save which made it,
// whatever else that save's BeforeSave does, and a save that throws in BeforeSave leaves nothing behind.

using DKNet.EfCore.AuditLogs;
using DKNet.EfCore.Hooks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace EfCore.AuditLogs.Tests;

public class NestedSaveFrameAuditTests
{
    #region Methods

    private static TestAuditEntity NewEntity(string name)
    {
        var entity = new TestAuditEntity { Name = name, Age = 1, IsActive = true, Balance = 1m };
        entity.SetCreatedOn("creator");
        return entity;
    }

    [Fact]
    public async Task TwoHookedNestedSavesInOneBeforeSave_PublishOuterEntryOnce()
    {
        // Arrange: the second nested save starts after the first one marked the outer entity.
        await using var h = await FrameAuditHarness.CreateAsync();
        var outer = NewEntity("Outer");
        h.Db.Add(outer);
        h.Script.Next = async c =>
        {
            c.DbContext.Add(NewEntity("First"));
            await c.DbContext.SaveChangesAsync();
            c.DbContext.Add(NewEntity("Second"));
            await c.DbContext.SaveChangesAsync();
        };

        // Act
        await h.Db.SaveChangesAsync();

        // Assert
        h.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id)).ShouldBe(1);
        h.Publisher.Received.Count.ShouldBe(3);
    }

    [Fact]
    public async Task HookedThenHooksDisabledNestedSaves_PublishOuterEntryOnce()
    {
        // Arrange: the hooks-disabled saves after the hooked one, one failing, run on the hook's own synchronous
        // frame and must not hide the hooked save's mark.
        await using var h = await FrameAuditHarness.CreateAsync();
        var outer = NewEntity("Outer");
        h.Db.Add(outer);
        h.Script.Next = c =>
        {
            c.DbContext.Add(NewEntity("First"));
            return c.DbContext.SaveChangesAsync();
        };
        h.Script.ThenSync = c =>
        {
            c.DbContext.Add(NewEntity("Second"));
            using (c.DbContext.DisableHooks()) c.DbContext.SaveChanges();
            var invalid = NewEntity(null!);
            c.DbContext.Add(invalid);
            using (c.DbContext.DisableHooks()) Should.Throw<DbUpdateException>(() => c.DbContext.SaveChanges());
            c.DbContext.Entry(invalid).State = EntityState.Detached;
        };

        // Act
        await h.Db.SaveChangesAsync();

        // Assert
        h.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id)).ShouldBe(1);
    }

    [Fact]
    public async Task SaveThatThrowsInBeforeSave_LaterNestedSavePublishesOuterEntryOnce()
    {
        // Arrange: the first save throws from BeforeSave, so EF raises neither SavedChanges nor SaveChangesFailed.
        await using var h = await FrameAuditHarness.CreateAsync();
        var outer = NewEntity("Outer");
        h.Db.Add(outer);
        h.Script.Next = _ => throw new InvalidOperationException("before save failed");
        await Should.ThrowAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
        h.Script.Next = c =>
        {
            c.DbContext.Add(NewEntity("Nested"));
            return c.DbContext.SaveChangesAsync();
        };

        // Act
        await h.Db.SaveChangesAsync();

        // Assert
        h.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id)).ShouldBe(1);
        h.Publisher.Received.Count.ShouldBe(2);
    }

    #endregion

    private sealed class FrameAuditHarness(ServiceProvider root, AsyncServiceScope scope) : IAsyncDisposable
    {
        public TestAuditDbContext Db { get; } = scope.ServiceProvider.GetRequiredService<TestAuditDbContext>();

        public CallCountingAuditPublisher Publisher { get; } =
            scope.ServiceProvider.GetAuditLogPublishers<TestAuditDbContext>().OfType<CallCountingAuditPublisher>().First();

        public ScriptedBeforeSaveHook Script { get; } =
            scope.ServiceProvider.GetRequiredKeyedService<ScriptedBeforeSaveHook>(typeof(TestAuditDbContext).FullName);

        public static async Task<FrameAuditHarness> CreateAsync()
        {
            var root = new ServiceCollection().AddLogging()
                .AddDbContextWithHook<TestAuditDbContext>((_, o) => o.UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), $"audit_frame_{Guid.NewGuid():N}.db")}"))
                .AddHook<TestAuditDbContext, ScriptedBeforeSaveHook>()
                .AddEfCoreAuditLogs<TestAuditDbContext, CallCountingAuditPublisher>()
                .BuildServiceProvider();
            var harness = new FrameAuditHarness(root, root.CreateAsyncScope());
            await harness.Db.Database.EnsureCreatedAsync();
            return harness;
        }

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            await root.DisposeAsync();
        }
    }
}
