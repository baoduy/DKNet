namespace EfCore.Events.Tests;

/// <summary>
///     DRK-2695 R4: what a save published earlier never makes a later save skip its entity. Here a nesting hook writes
///     the outer order with hooks disabled, so no hooked level publishes it and the outer save must.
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

    #endregion
}
