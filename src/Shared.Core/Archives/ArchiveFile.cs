namespace Shared.Core;

/// <summary>
/// The archive's file, read-only and seekable, for the libraries that need to seek in it. Every read checks the cancellation first, so a
/// cancel stops a read of any size at its next piece. A failure of the file is an <see cref="ArchiveFileException"/>.
/// </summary>
internal sealed class ArchiveFile : Stream
{
    private readonly FileStream _file;
    private readonly CancellationToken _cancellation;
    private readonly Action<long, long>? _progress;
    private readonly long _length;

    // The furthest byte that was read. A reader may seek back and read again, so the reads are not added up.
    private long _reached;

    /// <summary>Opens the file for reading. It may be read and deleted by others while it is open.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops the reads.</param>
    /// <param name="progress">Is told how far into the file the reads are, and its length when it was opened, or null.</param>
    internal ArchiveFile(string path, CancellationToken cancellation, Action<long, long>? progress = null)
    {
        _cancellation = cancellation;
        _progress = progress;
        try
        {
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            _length = progress is null ? 0 : _file.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It may be another part of a split archive than the one the user chose, so the message of the system, which names it, is kept.
            throw new ArchiveFileException($"The archive file cannot be read: {ex.Message}", ex);
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _file.Length;

    public override long Position
    {
        get => _file.Position;
        set => _file.Position = value;
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        _cancellation.ThrowIfCancellationRequested();
        try
        {
            return Reached(_file.Read(buffer, offset, count));
        }
        catch (IOException ex)
        {
            throw new ArchiveFileException($"The archive file cannot be read: {ex.Message}", ex);
        }
    }

    public override int Read(Span<byte> buffer)
    {
        _cancellation.ThrowIfCancellationRequested();
        try
        {
            return Reached(_file.Read(buffer));
        }
        catch (IOException ex)
        {
            throw new ArchiveFileException($"The archive file cannot be read: {ex.Message}", ex);
        }
    }

    // Reports a read that got further than any before. A file that grew since it was opened does not take it past its length.
    private int Reached(int read)
    {
        if (_progress is null)
        {
            return read;
        }

        long at = Math.Min(_file.Position, _length);
        if (at > _reached)
        {
            _reached = at;
            _progress(at, _length);
        }

        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        _cancellation.ThrowIfCancellationRequested();
        return _file.Seek(offset, origin);
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _file.Dispose();
        }

        base.Dispose(disposing);
    }
}
