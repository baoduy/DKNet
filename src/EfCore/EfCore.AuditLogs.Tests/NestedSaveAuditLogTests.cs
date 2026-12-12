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
