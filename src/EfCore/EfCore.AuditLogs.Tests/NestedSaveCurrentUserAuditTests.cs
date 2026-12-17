// DRK-2695: when a hook's BeforeSave nests a save that writes the outer entity, the outer level must not stamp
// "updated by" on that already-saved entity again: the row would be written a second time with no audit entry.

using DKNet.EfCore.AuditLogs;
using DKNet.EfCore.Hooks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace EfCore.AuditLogs.Tests;

public class NestedSaveCurrentUserAuditTests
{
    #region Methods

    [Fact]
    public async Task NestedSaveFromBeforeSave_WithCurrentUserProvider_KeepsPublishedUpdatedOn()
    {
        // Arrange: the nesting hook runs before the audit hook, and a current user stamps "updated by".
        var services = new ServiceCollection().AddLogging();
        services.AddDbContextWithHook<TestAuditDbContext>((_, o) =>
            o.UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), $"audit_nested_user_{Guid.NewGuid():N}.db")}"));
        services.AddHook<TestAuditDbContext, BeforeSaveNestingAuditHook>();
        services.AddEfCoreAuditLogs<TestAuditDbContext, CallCountingAuditPublisher>();
        services.AddCurrentUserProvider<TestAuditDbContext, MutableCurrentUserProvider>();
        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        ((MutableCurrentUserProvider)sp.GetRequiredService<ICurrentUserProvider>()).CurrentUser = "auditor";
        var db = sp.GetRequiredService<TestAuditDbContext>();
        await db.Database.EnsureCreatedAsync();

        var outer = new TestAuditEntity { Name = "Outer", Age = 1, IsActive = true, Balance = 1m };
        db.Add(outer);
        await db.SaveChangesAsync();
        outer.Notes = "changed";
        sp.GetRequiredKeyedService<BeforeSaveNestingAuditHook>(typeof(TestAuditDbContext).FullName).Mode = NestedSaveMode.Hooked;

        // Act
        await db.SaveChangesAsync();

        // Assert: the one Updated entry carries the values the row holds.
        var publisher = sp.GetAuditLogPublishers<TestAuditDbContext>().OfType<CallCountingAuditPublisher>().First();
        var updated = publisher.Received.Where(e => Equals(e.Keys["Id"], outer.Id) && e.Action == AuditLogAction.Updated).ToList();
        updated.Count.ShouldBe(1);
        updated[0].UpdatedBy.ShouldBe("auditor");
        updated[0].UpdatedOn.ShouldBe(outer.UpdatedOn);
    }

    #endregion
}
