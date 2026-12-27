namespace Shared.Core;

/// <summary>
/// Passes reads through to an inner stream, in pieces of at most 64 KiB, and checks for cancellation before each one. A tar.gz is read
/// through this, so that a cancel is seen at least every 64 KiB of the data, however much the reader asks for at once.
/// </summary>
internal sealed class ChunkLimitStream(Stream inner, CancellationToken cancellation) : ForwardStream
{
    private const int MaxRead = 64 * 1024;

    public override int Read(byte[] buffer, int offset, int count)
    {
        cancellation.ThrowIfCancellationRequested();
        return inner.Read(buffer, offset, Math.Min(count, MaxRead));
    }

    public override int Read(Span<byte> buffer)
    {
        cancellation.ThrowIfCancellationRequested();
        return inner.Read(buffer[..Math.Min(buffer.Length, MaxRead)]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
