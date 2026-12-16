// DRK-2695 R4: what a save published earlier never makes a later save skip its entity. Here a nesting hook writes
// the outer entity with hooks disabled, so no hooked level publishes it and the outer save must.

using DKNet.EfCore.AuditLogs;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace EfCore.AuditLogs.Tests;

public class NestedSaveStaleMarkAuditTests
{
    #region Methods

    [Theory]
    [InlineData(AuditLogAction.Updated)]
    [InlineData(AuditLogAction.Deleted)]
    public async Task HooksDisabledNestedSave_AfterEarlierPublish_OuterSavePublishesOnce(AuditLogAction action)
    {
        // Arrange: PrepareOuterAsync publishes the entity's Created entry in a save of its own first.
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(true);
        var outer = await harness.PrepareOuterAsync(action);
        harness.Nesting.Mode = NestedSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == action).ShouldBe(1);
    }

    [Fact]
    public async Task HooksDisabledNestedSave_AfterEarlierUpdatePublish_OuterSavePublishesSecondUpdate()
    {
        // Arrange: the first update is published by a plain save; the second is written by the nested save.
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(true);
        var outer = await harness.PrepareOuterAsync(AuditLogAction.Updated);
        await harness.Db.SaveChangesAsync();
        outer.Notes = "second";
        harness.Nesting.Mode = NestedSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == AuditLogAction.Updated).ShouldBe(2);
    }

    [Fact]
    public async Task ResaveMarkedModifiedWithoutValueChange_PublishesUpdatedEntryAgain()
    {
        // Arrange: the update is published and marked; the entity is then forced Modified with the same values, so it
        // is still pending when this save captures it.
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(true);
        var outer = await harness.PrepareOuterAsync(AuditLogAction.Updated);
        await harness.Db.SaveChangesAsync();
        harness.Db.Entry(outer).State = EntityState.Modified;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == AuditLogAction.Updated).ShouldBe(2);
    }

    // DRK-2696 B1: a mark from an earlier save must not match a later save's forced-Modified row that a
    // hooks-disabled nested save wrote with the same values.
    [Fact]
    public async Task HooksDisabledNestedSave_ForcedModifiedSameValuesAfterEarlierUpdate_PublishesUpdatedEntryAgain()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingHarness.CreateAsync(true);
        var outer = await harness.PrepareOuterAsync(AuditLogAction.Updated);
        await harness.Db.SaveChangesAsync();
        harness.Db.Entry(outer).State = EntityState.Modified;
        harness.Nesting.Mode = NestedSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Received.Count(e => Equals(e.Keys["Id"], outer.Id) && e.Action == AuditLogAction.Updated).ShouldBe(2);
    }

    #endregion
}
