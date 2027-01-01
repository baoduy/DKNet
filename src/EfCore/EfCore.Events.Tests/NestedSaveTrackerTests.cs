using DKNet.EfCore.Extensions.Snapshots;
using DKNet.EfCore.Shared;

namespace EfCore.Events.Tests;

/// <summary>
///     DRK-2920: the nested-save bookkeeping shared by <c>EventHook</c> and <c>EfCoreAuditHook</c>, tested once on the
///     one <c>NestedSaveTracker</c> source both assemblies compile (brief §6 R1–R3, §6a D1–D7). A fresh tracker's clock
///     is 0, so its first <c>Mark</c> stamps 1.
/// </summary>
public class NestedSaveTrackerTests
{
    #region Methods

    private static SnapshotEntityEntry EntryIn(TrackerDb db, Item item, EntityState state)
    {
        var entry = db.Entry(item);
        entry.State = state;
        return new SnapshotEntityEntry(entry);
    }

    // D1 (Unchanged / Detached: true) and D2 (Added / Modified / Deleted: false)
    [Theory]
    [InlineData(EntityState.Unchanged, true)]
    [InlineData(EntityState.Detached, true)]
    [InlineData(EntityState.Added, false)]
    [InlineData(EntityState.Modified, false)]
    [InlineData(EntityState.Deleted, false)]
    public void IsWrittenByNestedSave_EntryMarkedAfterSaveStart_TrueOnlyWhenUnchangedOrDetached(EntityState state,
        bool expected)
    {
        // Arrange
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        var item = new Item();
        tracker.Mark([item]);
        var entry = EntryIn(db, item, state);

        // Act
        var written = tracker.IsWrittenByNestedSave(entry, 0);

        // Assert
        written.ShouldBe(expected);
    }

    // D3
    [Fact]
    public void IsWrittenByNestedSave_EntityNeverMarked_ReturnsFalse()
    {
        // Arrange: another entity is marked, so the clock has moved past the save start.
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        tracker.Mark([new Item()]);
        var entry = EntryIn(db, new Item(), EntityState.Unchanged);

        // Act
        var written = tracker.IsWrittenByNestedSave(entry, 0);

        // Assert
        written.ShouldBeFalse();
    }

    // D4: marked at 1; a save that started at 1 (boundary) or at 2 (stale mark) did not see it written.
    [Theory]
    [InlineData(1L)]
    [InlineData(2L)]
    public void IsWrittenByNestedSave_MarkNotAfterSaveStart_ReturnsFalse(long saveStartedAt)
    {
        // Arrange
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        var item = new Item();
        tracker.Mark([item]);
        var entry = EntryIn(db, item, EntityState.Unchanged);

        // Act
        var written = tracker.IsWrittenByNestedSave(entry, saveStartedAt);

        // Assert
        written.ShouldBeFalse();
    }

    // R2
    [Fact]
    public void Mark_TwoEntitiesInOneCall_StampsBothWithTheSameClockValue()
    {
        // Arrange
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        var first = new Item();
        var second = new Item();

        // Act
        tracker.Mark([first, second]);

        // Assert: both marked at 1 — after a save that started at 0, not after one that started at 1.
        tracker.IsWrittenByNestedSave(EntryIn(db, first, EntityState.Unchanged), 0).ShouldBeTrue();
        tracker.IsWrittenByNestedSave(EntryIn(db, second, EntityState.Unchanged), 0).ShouldBeTrue();
        tracker.IsWrittenByNestedSave(EntryIn(db, first, EntityState.Unchanged), 1).ShouldBeFalse();
        tracker.IsWrittenByNestedSave(EntryIn(db, second, EntityState.Unchanged), 1).ShouldBeFalse();
    }

    // R3
    [Fact]
    public void Mark_EmptyInput_StillAdvancesTheClock()
    {
        // Arrange
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        var item = new Item();
        tracker.Mark([]);

        // Act: the empty call took 1, so this mark is 2.
        tracker.Mark([item]);

        // Assert
        tracker.IsWrittenByNestedSave(EntryIn(db, item, EntityState.Unchanged), 1).ShouldBeTrue();
    }

    [Fact]
    public void Mark_SameEntityAgain_MovesItsMarkToTheNewClockValue()
    {
        // Arrange
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        var item = new Item();
        tracker.Mark([item]);

        // Act: marked at 1, then re-marked at 2.
        tracker.Mark([item]);

        // Assert
        tracker.IsWrittenByNestedSave(EntryIn(db, item, EntityState.Unchanged), 1).ShouldBeTrue();
    }

    // D7
    [Fact]
    public void Mark_EmptyInput_ReturnsEmptySet()
    {
        // Act
        var marked = new NestedSaveTracker().Mark([]);

        // Assert
        marked.Count.ShouldBe(0);
    }

    // D7
    [Fact]
    public void Mark_SameReferenceTwice_ReturnsOneEntry()
    {
        // Arrange
        var tag = new Tag("outer");

        // Act
        var marked = new NestedSaveTracker().Mark([tag, tag]);

        // Assert
        marked.Count.ShouldBe(1);
        marked.Single().ShouldBeSameAs(tag);
    }

    // D7
    [Fact]
    public void Mark_TwoDistinctInstancesThatAreEqual_ReturnsTwoEntries()
    {
        // Arrange
        var first = new Tag("outer");
        var second = new Tag("outer");
        first.ShouldBe(second);

        // Act
        var marked = new NestedSaveTracker().Mark([first, second]);

        // Assert
        marked.Count.ShouldBe(2);
        marked.Contains(first).ShouldBeTrue();
        marked.Contains(second).ShouldBeTrue();
    }

    // D5
    [Fact]
    public void FollowSaves_FirstCallOnADbContext_ReturnsZero()
    {
        // Arrange
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        tracker.Mark([new Item()]);

        // Act
        var startedAt = tracker.FollowSaves(db);

        // Assert
        startedAt.ShouldBe(0);
    }

    // D5
    [Fact]
    public void FollowSaves_SecondCallOnSameDbContext_OpensOneFramePerSave()
    {
        // Arrange: the clock moves between the two FollowSaves subscriptions' handlers, so a second subscription
        // would open a second frame at 1 on top of the frame opened at 0.
        using var db = new TrackerDb();
        var tracker = new NestedSaveTracker();
        tracker.FollowSaves(db).ShouldBe(0);
        db.SavingChanges += (_, _) => tracker.Mark([]);
        tracker.FollowSaves(db).ShouldBe(0);
        long startedInSave = -1;
        db.SavingChanges += (_, _) => startedInSave = tracker.FollowSaves(db);

        // Act
        db.SaveChanges();

        // Assert
        startedInSave.ShouldBe(0);
        tracker.FollowSaves(db).ShouldBe(0);
    }

    // D6
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FollowSaves_SyncNestedSaveEnds_RestoresTheOuterFrame(bool nestedSaveFails)
    {
        // Arrange: the outer save opens its frame at 0; the nested save, on another DbContext, opens its frame at 1
        // and ends with SavedChanges, or with SaveChangesFailed (updating a row the store does not hold).
        using var outerDb = new TrackerDb();
        using var nestedDb = new TrackerDb();
        var tracker = new NestedSaveTracker();
        tracker.FollowSaves(outerDb);
        tracker.FollowSaves(nestedDb);
        if (nestedSaveFails) nestedDb.Entry(new Item()).State = EntityState.Modified;
        long startedInNested = -1;
        long startedAfterNested = -1;
        nestedDb.SavingChanges += (_, _) => startedInNested = tracker.FollowSaves(nestedDb);
        outerDb.SavingChanges += (_, _) =>
        {
            tracker.Mark([]);
            if (nestedSaveFails) Should.Throw<DbUpdateConcurrencyException>(() => nestedDb.SaveChanges());
            else nestedDb.SaveChanges();
            startedAfterNested = tracker.FollowSaves(outerDb);
        };

        // Act
        outerDb.SaveChanges();

        // Assert
        startedInNested.ShouldBe(1);
        startedAfterNested.ShouldBe(0);
        tracker.FollowSaves(outerDb).ShouldBe(0);
    }

    #endregion

    private sealed class TrackerDb() : DbContext(new DbContextOptionsBuilder<TrackerDb>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options)
    {
        public DbSet<Item> Items => Set<Item>();
    }

    private sealed class Item
    {
        public Guid Id { get; init; } = Guid.NewGuid();
    }

    private sealed record Tag(string Name);
}
