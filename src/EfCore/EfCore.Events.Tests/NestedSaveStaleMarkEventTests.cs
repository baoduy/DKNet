namespace EfCore.Events.Tests;

/// <summary>
///     DRK-2695 R4: what a save published earlier never makes a later save skip its entity. Here a nesting hook writes
///     the outer order with hooks disabled, so no hooked level publishes it and the outer save must. Also covers a
///     nested save that writes an entity with queued events but no declared ones.
/// </summary>
public class NestedSaveStaleMarkEventTests
{
    #region Methods

    [Fact]
    public async Task HooksDisabledNestedSave_AfterEarlierPublish_OuterSavePublishesDeletedEventOnce()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(true);
        var outer = await harness.AddSavedOrderAsync();
        harness.Db.Set<Order>().Remove(outer);
        harness.Nesting.Mode = NestedOrderSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderCancelledEvent>().Count(e => e.CompanyName == "Outer Pte Ltd").ShouldBe(1);
    }

    [Fact]
    public async Task HooksDisabledNestedSave_AfterEarlierUpdatePublish_OuterSavePublishesSecondUpdateOnce()
    {
        // Arrange: the first status change is published by a plain save; the second is written by the nested save.
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(true);
        var outer = await harness.AddSavedOrderAsync();
        outer.ChangeStatus("Packed");
        await harness.Db.SaveChangesAsync();
        outer.ChangeStatus("Shipped");
        harness.Nesting.Mode = NestedOrderSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderChangedEvent>().Count(e => e.Status == "Shipped").ShouldBe(1);
    }

    [Fact]
    public async Task ResaveMarkedModifiedWithoutValueChange_PublishesUpdatedEventAgain()
    {
        // Arrange: the first update is published and marked; the order is then forced Modified with the same values,
        // so it is still pending when this save captures it.
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(true);
        var outer = await harness.AddSavedOrderAsync();
        outer.UpdateDeliveryNote("Leave at door");
        await harness.Db.SaveChangesAsync();
        harness.Db.Entry(outer).State = EntityState.Modified;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderChangedEvent>().Count(e => e.DeliveryNote == "Leave at door").ShouldBe(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedSaveFromBeforeSave_EntityWithoutDeclaredEvents_PublishesQueuedEventOnce(bool nestingHookFirst)
    {
        // Arrange: Root declares no [RaisesEvent]; its event is queued with AddEvent.
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(nestingHookFirst);
        var root = new Root("Queued Root", "TestOwner");
        var queued = new EntityAddedEvent { Id = root.Id, Name = root.Name };
        root.AddEvent(queued);
        harness.Db.Set<Root>().Add(root);
        harness.Nesting.Mode = NestedOrderSaveMode.Hooked;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.Count(e => ReferenceEquals(e, queued)).ShouldBe(1);
        harness.Publisher.Published.OfType<OrderPlacedEvent>().Count(e => e.CompanyName == "Nested Pte Ltd").ShouldBe(1);
    }

    // DRK-2696 B1: a mark from an earlier save must not match a later save's forced-Modified row that a
    // hooks-disabled nested save wrote with the same values.
    [Fact]
    public async Task HooksDisabledNestedSave_ForcedModifiedSameValuesAfterEarlierUpdate_PublishesUpdatedEventAgain()
    {
        // Arrange
        await using var harness = await BeforeSaveNestingOrderHarness.CreateAsync(true);
        var outer = await harness.AddSavedOrderAsync();
        outer.UpdateDeliveryNote("Leave at door");
        await harness.Db.SaveChangesAsync();
        harness.Db.Entry(outer).State = EntityState.Modified;
        harness.Nesting.Mode = NestedOrderSaveMode.HooksDisabled;

        // Act
        await harness.Db.SaveChangesAsync();

        // Assert
        harness.Publisher.Published.OfType<OrderChangedEvent>().Count(e => e.DeliveryNote == "Leave at door").ShouldBe(2);
    }

    #endregion
}
