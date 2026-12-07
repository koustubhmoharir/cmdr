using System.Security.Cryptography;

namespace Csvedit.Core.Document;

/// <summary>
/// A write-only stream that feeds every byte written to an <see cref="IncrementalHash"/> and forwards it to the target, which it does not
/// dispose. Each write first checks the cancellation token, so a cancelled save stops at the next write.
/// </summary>
internal sealed class HashingStream(Stream target, IncrementalHash hash, CancellationToken cancellation) : Stream
{
    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        cancellation.ThrowIfCancellationRequested();
        hash.AppendData(buffer, offset, count);
        target.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        cancellation.ThrowIfCancellationRequested();
        hash.AppendData(buffer);
        target.Write(buffer);
    }

    public override void Flush() => target.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
