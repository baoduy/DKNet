// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Author: DRUNK Coding Team
// File: SaveAsyncNoOverwriteEdgeTests.cs
// Description: Edge cases around the atomic Overwrite = false save on the Local and S3 adapters (DRK-2643).

using System.Text;
using DKNet.Svc.BlobStorage.Local;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Svc.BlobStorage.Tests.Fixtures;

namespace Svc.BlobStorage.Tests;

public class SaveAsyncNoOverwriteEdgeTests(LocalBlobServiceFixture local, S3BlobServiceFixture s3)
    : IClassFixture<LocalBlobServiceFixture>, IClassFixture<S3BlobServiceFixture>
{
    #region Methods

    [Fact]
    public async Task Local_SaveAsync_NoOverwriteOntoExistingDirectory_ThrowsAccessDeniedAsBefore()
    {
        // DRK-2643 D5/R4: a directory at the file's path still fails with the access-denied error the
        // direct FileMode.Create save raised, never with "File already existed".
        var name = $"dir-{Guid.NewGuid():N}.txt";
        var path = Path.Combine(local.TestRoot, name);
        Directory.CreateDirectory(path);

        var action = () => local.Service.SaveAsync(
            new BlobDetails.BlobData(name, new BinaryData("data"u8.ToArray()))
                { Overwrite = false, Type = BlobTypes.File });

        var ex = await action.ShouldThrowAsync<UnauthorizedAccessException>();
        ex.Message.ShouldBe($"Access to the path '{path}' is denied.");
        Directory.Exists(path).ShouldBeTrue();
    }

    [Fact]
    public async Task Local_SaveAsync_OverwriteOntoExistingDirectory_ThrowsAccessDeniedAsBefore()
    {
        // DRK-2643 D5/R4: the same directory collision with Overwrite = true keeps the base error too.
        var name = $"dir-{Guid.NewGuid():N}.txt";
        var path = Path.Combine(local.TestRoot, name);
        Directory.CreateDirectory(path);

        var action = () => local.Service.SaveAsync(
            new BlobDetails.BlobData(name, new BinaryData("data"u8.ToArray()))
                { Overwrite = true, Type = BlobTypes.File });

        var ex = await action.ShouldThrowAsync<UnauthorizedAccessException>();
        ex.Message.ShouldBe($"Access to the path '{path}' is denied.");
        Directory.Exists(path).ShouldBeTrue();
    }

    [Fact]
    public async Task Local_SaveAsync_NoOverwriteOversizedNonSeekableStream_LeavesNoFileAndRetrySucceeds()
    {
        // DRK-2643 row 9 / R5: a save that fails mid-copy leaves the path absent, so a retry is not blocked.
        var folder = $"failed-save-{Guid.NewGuid():N}";
        var name = $"{folder}/big.txt";
        var path = Path.Combine(local.TestRoot, folder, "big.txt");
        var limited = CreateServiceWithOneMegabyteLimit();

        var action = () => limited.SaveAsync(
            new BlobDetails.BlobStreamData(name, new NonSeekableMemoryStream(new byte[2 * 1_000_000]))
                { Overwrite = false });

        var ex = await action.ShouldThrowAsync<FileLoadException>();
        ex.Message.ShouldBe("File size is invalid.");
        File.Exists(path).ShouldBeFalse();
        Directory.GetFiles(Path.Combine(local.TestRoot, folder)).ShouldBeEmpty();

        var saved = await limited.SaveAsync(
            new BlobDetails.BlobStreamData(name, new NonSeekableMemoryStream("retry"u8.ToArray()))
                { Overwrite = false });

        saved.ShouldBe(name);
        (await File.ReadAllTextAsync(path)).ShouldBe("retry");
    }

    [Fact]
    public async Task Local_SaveAsync_OverwriteOversizedNonSeekableStream_KeepsOldContent()
    {
        // DRK-2643 R5: with Overwrite = true a failed save leaves the old content, not a truncated file.
        var folder = $"failed-overwrite-{Guid.NewGuid():N}";
        var name = $"{folder}/kept.txt";
        var path = Path.Combine(local.TestRoot, folder, "kept.txt");
        var limited = CreateServiceWithOneMegabyteLimit();
        await limited.SaveAsync(new BlobDetails.BlobData(name, new BinaryData("old"u8.ToArray())));
        (await File.ReadAllTextAsync(path)).ShouldBe("old");

        var action = () => limited.SaveAsync(
            new BlobDetails.BlobStreamData(name, new NonSeekableMemoryStream(new byte[2 * 1_000_000]))
                { Overwrite = true });

        await action.ShouldThrowAsync<FileLoadException>();
        (await File.ReadAllTextAsync(path)).ShouldBe("old");
        Directory.GetFiles(Path.Combine(local.TestRoot, folder)).ShouldBe([path]);
    }

    [Fact]
    public async Task Local_SaveAsync_CancelledSave_LeavesNoFile()
    {
        // DRK-2643 R5: a cancelled save leaves the path absent.
        var folder = $"cancelled-save-{Guid.NewGuid():N}";
        var name = $"{folder}/cancelled.txt";
        Directory.CreateDirectory(Path.Combine(local.TestRoot, folder));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var action = () => local.Service.SaveAsync(
            new BlobDetails.BlobStreamData(name, new MemoryStream("data"u8.ToArray())) { Overwrite = false },
            cts.Token);

        await action.ShouldThrowAsync<TaskCanceledException>();
        Directory.GetFiles(Path.Combine(local.TestRoot, folder)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Local_SaveAsync_NoOverwriteNameWithoutExtensionSavedTwice_SecondThrowsAndFirstContentKept()
    {
        // DRK-2643 row 10 / R4: a name without an extension defaults to BlobTypes.Directory, so the pre-check
        // misses the existing file; the atomic move still refuses it.
        var name = $"readme-{Guid.NewGuid():N}";
        var path = Path.Combine(local.TestRoot, name);
        await local.Service.SaveAsync(new BlobDetails.BlobData(name, new BinaryData("first"u8.ToArray())));

        var action = () => local.Service.SaveAsync(
            new BlobDetails.BlobData(name, new BinaryData("second"u8.ToArray())));

        var ex = await action.ShouldThrowAsync<InvalidOperationException>();
        ex.Message.ShouldBe("File already existed");
        (await File.ReadAllTextAsync(path)).ShouldBe("first");
    }

    [Fact]
    public async Task S3_SaveAsync_NoOverwriteKeyDifferingOnlyByCase_SavesBothObjects()
    {
        // DRK-2643 D10: S3 keys are case-sensitive, so a case variant of an existing key is a new object.
        var id = Guid.NewGuid().ToString("N");
        var upper = $"Case-{id}.txt";
        var lower = $"case-{id}.txt";

        await s3.Service.SaveAsync(new BlobDetails.BlobData(upper, new BinaryData("upper"u8.ToArray()))
            { Overwrite = false, Type = BlobTypes.File });
        var saved = await s3.Service.SaveAsync(new BlobDetails.BlobData(lower, new BinaryData("lower"u8.ToArray()))
            { Overwrite = false, Type = BlobTypes.File });

        saved.ShouldBe(lower);
        var upperResult = await s3.Service.GetAsync(new BlobRequest(upper) { Type = BlobTypes.File });
        var lowerResult = await s3.Service.GetAsync(new BlobRequest(lower) { Type = BlobTypes.File });
        Encoding.UTF8.GetString(upperResult!.Data.ToArray()).ShouldBe("upper");
        Encoding.UTF8.GetString(lowerResult!.Data.ToArray()).ShouldBe("lower");
    }

    private LocalBlobService CreateServiceWithOneMegabyteLimit() =>
        new(Options.Create(new LocalDirectoryOptions { RootFolder = local.TestRoot, MaxFileSizeInMb = 1 }),
            NullLogger<LocalBlobService>.Instance);

    #endregion
}
