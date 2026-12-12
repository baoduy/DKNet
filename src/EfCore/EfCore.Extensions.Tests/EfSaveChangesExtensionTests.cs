// <copyright file="EfSaveChangesExtensionTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.EfCore.Extensions.Extensions;
using Moq;

namespace EfCore.Extensions.Tests;

/// <summary>
///     Direct tests of <see cref="EfSaveChangesExtension.SaveChangesWithConcurrencyHandlingAsync" />, one per
///     resolution the handler can answer, including the retry budget boundary set by
///     <see cref="IEfCoreExceptionHandler.MaxRetryCount" />.
/// </summary>
public class EfSaveChangesExtensionTests
{
    #region Methods

    [Fact]
    public async Task SaveChangesWithConcurrencyHandlingAsync_WhenHandlerRethrows_ThrowsSameExceptionAfterOneCall()
    {
        // Arrange
        var conflict = NewConflict();
        var db = DbContextThatConflicts(conflict, 1);
        var handler = new CountingHandler(EfConcurrencyResolution.RethrowException, 3);

        // Act
        var thrown = await Should.ThrowAsync<DbUpdateConcurrencyException>(() =>
            db.Object.SaveChangesWithConcurrencyHandlingAsync(handler));

        // Assert
        thrown.ShouldBeSameAs(conflict);
        handler.Calls.ShouldBe(1);
        db.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task SaveChangesWithConcurrencyHandlingAsync_WhenHandlerIgnoresChanges_ReturnsZeroAfterOneCall()
    {
        // Arrange
        var db = DbContextThatConflicts(NewConflict(), 1);
        var handler = new CountingHandler(EfConcurrencyResolution.IgnoreChanges, 3);

        // Act
        var saved = await db.Object.SaveChangesWithConcurrencyHandlingAsync(handler);

        // Assert
        saved.ShouldBe(0);
        handler.Calls.ShouldBe(1);
        db.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task SaveChangesWithConcurrencyHandlingAsync_WhenLastAllowedRetrySucceeds_ReturnsSavedCount()
    {
        // Arrange: MaxRetryCount = 3, so three conflicts are retried and the fourth save succeeds.
        var db = DbContextThatConflicts(NewConflict(), 3, 5);
        var handler = new CountingHandler(EfConcurrencyResolution.RetrySaveChanges, 3);

        // Act
        var saved = await db.Object.SaveChangesWithConcurrencyHandlingAsync(handler);

        // Assert
        saved.ShouldBe(5);
        handler.Calls.ShouldBe(3);
        db.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    public async Task SaveChangesWithConcurrencyHandlingAsync_WhenRetriesExhausted_RethrowsOriginalException()
    {
        // Arrange: every save conflicts; MaxRetryCount = 3 allows three retries, so the handler sees four conflicts.
        var conflict = NewConflict();
        var db = DbContextThatConflicts(conflict, int.MaxValue);
        var handler = new CountingHandler(EfConcurrencyResolution.RetrySaveChanges, 3);

        // Act
        var thrown = await Should.ThrowAsync<DbUpdateConcurrencyException>(() =>
            db.Object.SaveChangesWithConcurrencyHandlingAsync(handler));

        // Assert
        thrown.ShouldBeSameAs(conflict);
        handler.Calls.ShouldBe(4);
        db.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    public async Task SaveChangesWithConcurrencyHandlingAsync_WhenMaxRetryCountIsZero_RethrowsAfterOneCall()
    {
        // Arrange
        var conflict = NewConflict();
        var db = DbContextThatConflicts(conflict, int.MaxValue);
        var handler = new CountingHandler(EfConcurrencyResolution.RetrySaveChanges, 0);

        // Act
        var thrown = await Should.ThrowAsync<DbUpdateConcurrencyException>(() =>
            db.Object.SaveChangesWithConcurrencyHandlingAsync(handler));

        // Assert
        thrown.ShouldBeSameAs(conflict);
        handler.Calls.ShouldBe(1);
        db.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task SaveChangesWithConcurrencyHandlingAsync_WhenHandlerIsNullAndConflictHasNoEntries_Rethrows()
    {
        // Arrange: the default EfCoreExceptionHandler answers RethrowException for a conflict with no entries.
        var conflict = NewConflict();
        var db = DbContextThatConflicts(conflict, int.MaxValue);

        // Act
        var thrown = await Should.ThrowAsync<DbUpdateConcurrencyException>(() =>
            db.Object.SaveChangesWithConcurrencyHandlingAsync(null));

        // Assert
        thrown.ShouldBeSameAs(conflict);
        db.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    /// <summary>
    ///     A <see cref="DbContext" /> whose <c>SaveChangesAsync</c> throws <paramref name="conflict" /> for the first
    ///     <paramref name="conflicts" /> calls, then returns <paramref name="savedCount" />.
    /// </summary>
    private static Mock<DbContext> DbContextThatConflicts(
        DbUpdateConcurrencyException conflict,
        int conflicts,
        int savedCount = 0)
    {
        var db = new Mock<DbContext>();
        var calls = 0;
        db.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ++calls <= conflicts ? Task.FromException<int>(conflict) : Task.FromResult(savedCount));
        return db;
    }

    private static DbUpdateConcurrencyException NewConflict() =>
        new("Database operation expected to affect 1 row(s) but actually affected 0 row(s);", []);

    #endregion

    /// <summary>
    ///     Answers every conflict with one fixed resolution and counts how often it was asked.
    /// </summary>
    private sealed class CountingHandler(EfConcurrencyResolution resolution, int maxRetryCount)
        : IEfCoreExceptionHandler
    {
        #region Properties

        public int Calls { get; private set; }

        public int MaxRetryCount => maxRetryCount;

        #endregion

        #region Methods

        public Task<EfConcurrencyResolution> HandlingAsync(
            DbContext context,
            DbUpdateConcurrencyException exception,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(resolution);
        }

        #endregion
    }
}
