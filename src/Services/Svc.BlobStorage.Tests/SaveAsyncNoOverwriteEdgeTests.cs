// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Author: DRUNK Coding Team
// File: SaveAsyncNoOverwriteEdgeTests.cs
// Description: Edge cases around the atomic Overwrite = false save on the Local and S3 adapters (DRK-2643).

using System.Text;
using Svc.BlobStorage.Tests.Fixtures;

namespace Svc.BlobStorage.Tests;

public class SaveAsyncNoOverwriteEdgeTests(LocalBlobServiceFixture local, S3BlobServiceFixture s3)
    : IClassFixture<LocalBlobServiceFixture>, IClassFixture<S3BlobServiceFixture>
{
    #region Methods

    [Fact]
    public async Task Local_SaveAsync_OverwriteWhileFileLockedByAnotherWriter_PropagatesIOException()
    {
        // DRK-2643 R3: with Overwrite = true an I/O failure is never translated into the "already existed" error.
        var fileName = $"locked-{Guid.NewGuid():N}.txt";
        var path = Path.Combine(local.TestRoot, fileName);
        await File.WriteAllTextAsync(path, "held");

        await using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            var action = () => local.Service.SaveAsync(
                new BlobDetails.BlobData(fileName, new BinaryData("new"u8.ToArray()))
                    { Overwrite = true, Type = BlobTypes.File });

            await action.ShouldThrowAsync<IOException>();
        }

        (await File.ReadAllTextAsync(path)).ShouldBe("held");
    }

    [Fact]
    public async Task Local_SaveAsync_NoOverwriteOntoExistingDirectory_ThrowsAccessDeniedAsBefore()
    {
        // DRK-2643 D5/R4: a directory at the file's path still fails with the access-denied error the
        // FileMode.Create save raised, never with "File already existed".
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

    #endregion
}
