using System.Runtime.CompilerServices;
using Svc.BlobStorage.Tests.Fixtures;

namespace Svc.BlobStorage.Tests;

public class BlobServiceTests
{
    #region Methods

    [Theory]
    [InlineData("file.txt", "/file.txt")]
    [InlineData("/file.txt", "/file.txt")]
    [InlineData("folder/file.txt", "/folder/file.txt")]
    [InlineData("/folder/file.txt", "/folder/file.txt")]
    [InlineData("", "/")]
    public void GetBlobLocation_ShouldAddLeadingSlashIfMissing(string itemName, string expectedLocation)
    {
        // Arrange
        var options = new BlobServiceOptions();
        var service = new TestBlobService(options);
        var request = new BlobRequest(itemName);

        // Act
        var result = service.TestGetBlobLocation(request);

        // Assert
        result.ShouldBe(expectedLocation);
    }

    [Fact]
    public async Task GetItemAsync_WithNoResults_ShouldReturnNull()
    {
        // Arrange
        var options = new BlobServiceOptions();
        var service = new TestBlobService(options);
        var request = new BlobRequest("nonexistent.txt");

        // Act
        var result = await service.GetItemAsync(request);

        // Assert
        result.ShouldBeNull();
    }

    [Fact]
    public async Task GetItemAsync_WithOneResult_ReturnsThatItem()
    {
        var only = new BlobDetails.BlobResult("/a.txt");
        var service = new TestBlobService(new BlobServiceOptions(), only);

        var result = await service.GetItemAsync(new BlobRequest("a.txt"));

        result.ShouldBeSameAs(only);
        service.ListingDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task GetItemAsync_WithManyResults_ReturnsFirstWithoutReadingTheRest()
    {
        var first = new BlobDetails.BlobResult("/a.txt");
        var service = new TestBlobService(
            new BlobServiceOptions(), first, new BlobDetails.BlobResult("/b.txt"), new BlobDetails.BlobResult("/c.txt"));

        var result = await service.GetItemAsync(new BlobRequest("a.txt"));

        result.ShouldBeSameAs(first);
        service.ItemsYielded.ShouldBe(1);
        service.ListingDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task GetItemAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        var service = new TestBlobService(new BlobServiceOptions(), new BlobDetails.BlobResult("/a.txt"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => service.GetItemAsync(new BlobRequest("a.txt"), cts.Token));

        service.ItemsYielded.ShouldBe(0);
    }

    [Fact]
    public async Task OpenReadAsync_Default_ReturnsStreamOverGetAsyncData()
    {
        var service = new TestBlobService(new BlobServiceOptions())
        {
            Stored = new BlobDetails.BlobDataResult("/a.txt", BinaryData.FromString("hello"))
        };

        await using var stream = await service.OpenReadAsync(new BlobRequest("a.txt"));

        stream.ShouldNotBeNull();
        using var reader = new StreamReader(stream);
        (await reader.ReadToEndAsync()).ShouldBe("hello");
    }

    [Fact]
    public async Task OpenReadAsync_DefaultWithMissingBlob_ReturnsNull()
    {
        var service = new TestBlobService(new BlobServiceOptions());

        var stream = await service.OpenReadAsync(new BlobRequest("missing.txt"));

        stream.ShouldBeNull();
    }

    [Fact]
    public async Task SaveAsync_DefaultStreamOverload_BuffersAndDelegatesWithOverwriteAndContentType()
    {
        var service = new TestBlobService(new BlobServiceOptions());
        await using var content = new MemoryStream("hello"u8.ToArray());
        var blob = new BlobDetails.BlobStreamData("a.txt", content) { Overwrite = true, ContentType = "text/custom" };

        var location = await service.SaveAsync(blob);

        location.ShouldBe("/a.txt");
        service.Saved.ShouldNotBeNull();
        service.Saved.Name.ShouldBe("a.txt");
        service.Saved.Data.ToString().ShouldBe("hello");
        service.Saved.Overwrite.ShouldBeTrue();
        service.Saved.ContentType.ShouldBe("text/custom");
    }

    [Fact]
    public void ValidateFile_WithCaseInsensitiveExtension_ShouldNotThrow()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"]
        };
        var service = new TestBlobService(options);
        var data = BinaryData.FromString("test content");
        var blobData = new BlobDetails.BlobData("test.TXT", data);

        // Act & Assert
        Should.NotThrow(() => service.TestValidateFile(blobData));
    }

    [Fact]
    public void ValidateFile_WithFileNameTooLong_ShouldThrowFileLoadException()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"],
            MaxFileNameLength = 5
        };
        var service = new TestBlobService(options);
        var data = BinaryData.FromString("test content");
        var blobData = new BlobDetails.BlobData("verylongfilename.txt", data);

        // Act & Assert
        var exception = Should.Throw<FileLoadException>(() => service.TestValidateFile(blobData));
        exception.Message.ShouldBe("File name is invalid.");
    }

    [Fact]
    public void ValidateFile_WithFileTooLarge_ShouldThrowFileLoadException()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"],
            MaxFileSizeInMb = 1
        };
        var service = new TestBlobService(options);

        // Create a large file (2MB)
        var largeContent = new string('x', 2 * 1024 * 1024);
        var data = BinaryData.FromString(largeContent);
        var blobData = new BlobDetails.BlobData("test.txt", data);

        // Act & Assert
        var exception = Should.Throw<FileLoadException>(() => service.TestValidateFile(blobData));
        exception.Message.ShouldBe("File size is invalid.");
    }

    [Fact]
    public void ValidateFile_WithInvalidExtension_ShouldThrowFileLoadException()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"]
        };
        var service = new TestBlobService(options);
        var data = BinaryData.FromString("test content");
        var blobData = new BlobDetails.BlobData("test.pdf", data);

        // Act & Assert
        var exception = Should.Throw<FileLoadException>(() => service.TestValidateFile(blobData));
        exception.Message.ShouldBe("File extension is invalid.");
    }

    [Fact]
    public void ValidateFile_WithNoExtension_ShouldThrowFileLoadException()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"]
        };
        var service = new TestBlobService(options);
        var data = BinaryData.FromString("test content");
        var blobData = new BlobDetails.BlobData("testfile", data);

        // Act & Assert
        var exception = Should.Throw<FileLoadException>(() => service.TestValidateFile(blobData));
        exception.Message.ShouldBe("File extension is invalid.");
    }

    [Fact]
    public void ValidateFile_WithEmptyIncludedExtensionsAndNoExtension_ShouldNotThrow()
    {
        // Arrange — an empty allow-list disables the extension check, so a name without an extension is accepted.
        var options = new BlobServiceOptions();
        var service = new TestBlobService(options);
        var data = BinaryData.FromString("test content");
        var blobData = new BlobDetails.BlobData("testfile", data);

        // Act & Assert
        Should.NotThrow(() => service.TestValidateFile(blobData));
    }

    [Fact]
    public void ValidateFile_WithNoMaximumLimits_ShouldOnlyCheckExtension()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"],
            MaxFileNameLength = 0, // No limit
            MaxFileSizeInMb = 0 // No limit
        };
        var service = new TestBlobService(options);

        // Create a large file with long name
        var largeContent = new string('x', 10 * 1024 * 1024); // 10MB
        var data = BinaryData.FromString(largeContent);
        var blobData = new BlobDetails.BlobData("very_long_file_name_that_exceeds_typical_limits.txt", data);

        // Act & Assert
        Should.NotThrow(() => service.TestValidateFile(blobData));
    }

    [Fact]
    public void ValidateFile_WithValidFile_ShouldNotThrow()
    {
        // Arrange
        var options = new BlobServiceOptions
        {
            IncludedExtensions = [".txt"],
            MaxFileNameLength = 100,
            MaxFileSizeInMb = 10
        };
        var service = new TestBlobService(options);
        var data = BinaryData.FromString("test content");
        var blobData = new BlobDetails.BlobData("test.txt", data);

        // Act & Assert
        Should.NotThrow(() => service.TestValidateFile(blobData));
    }

    [Fact]
    public void ValidateFile_Stream_WithInvalidExtension_ShouldThrowFileLoadException()
    {
        // Arrange — the stream overload shares name/extension validation with the BinaryData overload.
        var options = new BlobServiceOptions { IncludedExtensions = [".txt"] };
        var service = new TestBlobService(options);
        var blobData = new BlobDetails.BlobStreamData("test.pdf", new MemoryStream("test"u8.ToArray()));

        // Act & Assert
        var exception = Should.Throw<FileLoadException>(() => service.TestValidateFile(blobData));
        exception.Message.ShouldBe("File extension is invalid.");
    }

    [Fact]
    public void ValidateFile_Stream_SeekableWithinLimit_ShouldReturnSameStreamInstance()
    {
        // Arrange — a seekable stream's size is known upfront, so no wrapping is needed.
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var stream = new MemoryStream("test content"u8.ToArray());
        var blobData = new BlobDetails.BlobStreamData("test.txt", stream);

        // Act
        var result = service.TestValidateFile(blobData);

        // Assert
        result.ShouldBeSameAs(stream);
    }

    [Fact]
    public void ValidateFile_Stream_SeekableOversized_ShouldThrowImmediatelyWithoutReading()
    {
        // Arrange — size is checked via Stream.Length before a single byte is read.
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var stream = new MemoryStream(new byte[2 * 1_000_000]);
        var blobData = new BlobDetails.BlobStreamData("test.txt", stream);

        // Act & Assert
        var exception = Should.Throw<FileLoadException>(() => service.TestValidateFile(blobData));
        exception.Message.ShouldBe("File size is invalid.");
        stream.Position.ShouldBe(0); // proves it never read the stream to measure it
    }

    [Fact]
    public async Task ValidateFile_Stream_NonSeekableWithinLimit_ShouldReadFullyWithoutThrowing()
    {
        // Arrange — a non-seekable source can't report Length, so the limit is enforced while copying.
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var payload = "test content"u8.ToArray();
        var blobData = new BlobDetails.BlobStreamData("test.txt", new NonSeekableMemoryStream(payload));

        // Act
        var wrapped = service.TestValidateFile(blobData);
        using var destination = new MemoryStream();
        await wrapped.CopyToAsync(destination);

        // Assert
        destination.ToArray().ShouldBe(payload);
    }

    [Fact]
    public async Task ValidateFile_Stream_NonSeekableOversized_ShouldThrowWhileCopyingRatherThanSkipTheCheck()
    {
        // Arrange — length is unknowable upfront for a non-seekable stream; the limit must not be silently
        // skipped, so the wrapper aborts once the running byte count exceeds the ceiling.
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var payload = new byte[2 * 1_000_000];
        var blobData = new BlobDetails.BlobStreamData("test.txt", new NonSeekableMemoryStream(payload));

        // Act
        var wrapped = service.TestValidateFile(blobData);

        // Assert
        using var destination = new MemoryStream();
        var exception = await Should.ThrowAsync<FileLoadException>(() => wrapped.CopyToAsync(destination));
        exception.Message.ShouldBe("File size is invalid.");
    }

    [Fact]
    public void ValidateFile_Stream_NonSeekableSyncRead_ShouldCallSourceSyncReadNotAsync()
    {
        // Arrange — S1: the synchronous Read override must delegate to the source's synchronous Read
        // directly, never bridge through ReadAsync().GetAwaiter().GetResult().
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var source = new RecordingNonSeekableStream("test content"u8.ToArray());
        var blobData = new BlobDetails.BlobStreamData("test.txt", source);
        var wrapped = service.TestValidateFile(blobData);

        // Act
        var buffer = new byte[64];
        wrapped.Read(buffer, 0, buffer.Length);

        // Assert
        source.SyncReadCalls.ShouldBe(1);
        source.AsyncReadCalls.ShouldBe(0);
    }

    [Fact]
    public void ValidateFile_Stream_NonSeekableSyncReadOversized_ShouldThrowFileLoadException()
    {
        // Arrange — S2: the synchronous Read path still enforces the ceiling, pinning behaviour
        // preservation across the sync-over-async removal.
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var source = new RecordingNonSeekableStream(new byte[2_000_000]);
        var blobData = new BlobDetails.BlobStreamData("test.txt", source);
        var wrapped = service.TestValidateFile(blobData);

        // Act & Assert
        using var destination = new MemoryStream();
        var exception = Should.Throw<FileLoadException>(() => wrapped.CopyTo(destination));
        exception.Message.ShouldBe("File size is invalid.");
    }

    [Fact]
    public void ValidateFile_Stream_NonSeekableWrapped_UnsupportedMembersShouldThrowNotSupportedException()
    {
        // Arrange — the wrapper is read-only and non-seekable; every member outside Read/ReadAsync/Flush
        // must refuse rather than silently no-op.
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var source = new NonSeekableMemoryStream("test content"u8.ToArray());
        var blobData = new BlobDetails.BlobStreamData("test.txt", source);
        var wrapped = service.TestValidateFile(blobData);

        // Act & Assert
        Should.Throw<NotSupportedException>(() => wrapped.Length);
        Should.Throw<NotSupportedException>(() => wrapped.Position);
        Should.Throw<NotSupportedException>(() => wrapped.Position = 0);
        Should.Throw<NotSupportedException>(() => wrapped.Seek(0, SeekOrigin.Begin));
        Should.Throw<NotSupportedException>(() => wrapped.SetLength(1));
        Should.Throw<NotSupportedException>(() => wrapped.Write([1], 0, 1));
    }

    [Fact]
    public void ValidateFile_Stream_NonSeekableWrapped_CanWriteIsFalseAndFlushIsNoOp()
    {
        // Arrange
        var options = new BlobServiceOptions { MaxFileSizeInMb = 1 };
        var service = new TestBlobService(options);
        var source = new NonSeekableMemoryStream("test content"u8.ToArray());
        var blobData = new BlobDetails.BlobStreamData("test.txt", source);
        var wrapped = service.TestValidateFile(blobData);

        // Act & Assert
        wrapped.CanWrite.ShouldBeFalse();
        Should.NotThrow(wrapped.Flush);
    }

    /// <summary>
    ///     A non-seekable stream that counts sync <see cref="Read(byte[],int,int)" /> calls and async
    ///     <see cref="ReadAsync(Memory{byte},CancellationToken)" /> calls separately, to prove S1: the
    ///     synchronous <c>SizeLimitedStream.Read</c> must not bridge to the async path. Overrides both members
    ///     explicitly — the base <see cref="Stream" /> class routes one into the other when only one is
    ///     overridden, which would make the counters lie.
    /// </summary>
    private sealed class RecordingNonSeekableStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);

        public int SyncReadCalls { get; private set; }

        public int AsyncReadCalls { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            SyncReadCalls++;
            return _inner.Read(buffer, offset, count);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            AsyncReadCalls++;
            return _inner.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    #endregion

    private class TestBlobService(BlobServiceOptions options, params BlobDetails.BlobResult[] items)
        : BlobService(options)
    {
        #region Properties

        public int ItemsYielded { get; private set; }

        public bool ListingDisposed { get; private set; }

        public BlobDetails.BlobDataResult? Stored { get; init; }

        public BlobDetails.BlobData? Saved { get; private set; }

        #endregion

        #region Methods

        public override Task<bool> CheckExistsAsync(BlobRequest blob, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public override Task<bool> DeleteAsync(BlobRequest blob, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public override Task<BlobDetails.BlobDataResult?>
            GetAsync(BlobRequest blob, CancellationToken cancellationToken = default) => Task.FromResult(Stored);

        public override Task<Uri> GetPublicAccessUrl(
            BlobRequest blob,
            TimeSpan? expiresFromNow = null,
            CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public override async IAsyncEnumerable<BlobDetails.BlobResult> ListItemsAsync(
            BlobRequest blob,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            try
            {
                foreach (var item in items)
                {
                    ItemsYielded++;
                    yield return item;
                }
            }
            finally
            {
                ListingDisposed = true;
            }
        }

        public override Task<string> SaveAsync(BlobDetails.BlobData blob,
            CancellationToken cancellationToken = default)
        {
            Saved = blob;
            return Task.FromResult("/" + blob.Name);
        }

        // Expose protected methods for testing
        public string TestGetBlobLocation(BlobRequest item) => GetBlobLocation(item);

        public void TestValidateFile(BlobDetails.BlobData item) => ValidateFile(item);

        public Stream TestValidateFile(BlobDetails.BlobStreamData item) => ValidateFile(item);

        #endregion
    }
}