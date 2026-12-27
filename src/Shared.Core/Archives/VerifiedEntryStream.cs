namespace Shared.Core;

/// <summary>
/// The content of one zip entry, checked while it is read. .NET does not check the CRC-32 or the length of an entry for you. Reading more
/// than the entry declares stops at once, so that a lying archive cannot write more than its header says. At the end the length and the
/// CRC-32 must match when one is given, and a mismatch is an <see cref="ArchiveException"/>, so that a damaged file is never half taken as good.
/// A reader whose library checks the CRC-32 itself, or does not store one, gives null, and only the length is checked then.
/// </summary>
internal sealed class VerifiedEntryStream(Stream inner, string archiveName, string entryName, long length, uint? crc) : ForwardStream
{
    private long _read;
    private uint _running = ArchiveCrc32.Initial;

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count == 0)
        {
            return 0;
        }

        // One byte beyond the declared length is asked for, so that more data than declared is seen rather than trusted.
        int limit = (int)Math.Min(count, length - _read + 1);
        int read = inner.Read(buffer, offset, limit);
        if (read == 0)
        {
            if (_read != length)
            {
                throw Damaged($"its content is {_read:N0} bytes, but its header says {length:N0}");
            }

            if (crc is { } expected && ArchiveCrc32.Finish(_running) != expected)
            {
                throw Damaged("its checksum is wrong");
            }

            return 0;
        }

        _read += read;
        if (_read > length)
        {
            throw Damaged($"it holds more data than its header says, which is {length:N0} bytes");
        }

        _running = ArchiveCrc32.Update(_running, buffer.AsSpan(offset, read));
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        byte[] rented = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Min(buffer.Length, 64 * 1024));
        try
        {
            int read = Read(rented, 0, Math.Min(buffer.Length, rented.Length));
            rented.AsSpan(0, read).CopyTo(buffer);
            return read;
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(rented);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    private ArchiveException Damaged(string reason) =>
        new($"'{entryName}' in '{archiveName}' is damaged: {reason}.");
}
