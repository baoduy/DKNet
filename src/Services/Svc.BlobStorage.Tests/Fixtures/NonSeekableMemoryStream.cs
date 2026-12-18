namespace Svc.BlobStorage.Tests.Fixtures;

/// <summary>
///     A <see cref="MemoryStream" />-backed stream that reports <see cref="CanSeek" /> as <c>false</c> and throws on
///     <see cref="Length" />, to exercise the non-seekable size-enforcement path the way a live network response
///     stream (S3/Azure) would behave.
/// </summary>
public sealed class NonSeekableMemoryStream(byte[] data) : Stream
{
    #region Fields

    private readonly MemoryStream _inner = new(data);

    #endregion

    #region Properties

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    #endregion

    #region Methods

    public override void Flush() => _inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    #endregion
}
