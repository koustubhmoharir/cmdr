namespace Csvedit.Core.Document;

/// <summary>
/// The bytes of a document's base file. Each <see cref="OpenRead"/> call returns a new, independent, seekable, read-only stream
/// that the caller disposes, so the UI's page reads, the background index scan and searches can run at the same time.
/// </summary>
public interface IByteSource : IDisposable
{
    /// <summary>The current length of the bytes, in bytes.</summary>
    long Length { get; }

    /// <summary>Opens a new independent seekable read-only stream over the bytes. The caller disposes it.</summary>
    Stream OpenRead();
}

/// <summary>
/// A file on disk, read as it is now. The file is opened with <see cref="FileShare.ReadWrite"/> and <see cref="FileShare.Delete"/>
/// so that other programs can still write it; the external-change check catches that. Disposing the source does nothing.
/// </summary>
public sealed class FileSource : IByteSource
{
    private readonly string _path;

    /// <summary>Creates a source for the file at path. The file is not opened until <see cref="OpenRead"/>.</summary>
    public FileSource(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = path;
    }

    /// <summary>The file's length now; read again on each call.</summary>
    public long Length => new FileInfo(_path).Length;

    /// <summary>Opens the file for reading, shared with writers and deleters.</summary>
    /// <exception cref="IOException">The file cannot be opened.</exception>
    public Stream OpenRead() => new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Does nothing: the file belongs to the user.</summary>
    public void Dispose()
    {
    }
}

/// <summary>
/// Bytes held in memory. The array is not copied: the caller must not change it after giving it to the source.
/// </summary>
public sealed class MemorySource : IByteSource
{
    private readonly byte[] _bytes;

    /// <summary>Creates a source over bytes.</summary>
    public MemorySource(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        _bytes = bytes;
    }

    /// <summary>The number of bytes.</summary>
    public long Length => _bytes.Length;

    /// <summary>Opens a read-only stream over the array; each call returns its own stream.</summary>
    public Stream OpenRead() => new MemoryStream(_bytes, writable: false);

    /// <summary>Does nothing: the array is released with the last reference to it.</summary>
    public void Dispose()
    {
    }
}

/// <summary>
/// A file this program wrote for a document generation (the base of a generation). It is read like <see cref="FileSource"/>, and
/// <see cref="Dispose"/> deletes it. Once disposed, <see cref="OpenRead"/> throws <see cref="ObjectDisposedException"/>.
/// </summary>
public sealed class TempFileSource : IByteSource
{
    private readonly string _path;
    private bool _disposed;

    /// <summary>Creates a source for the temp file at path.</summary>
    public TempFileSource(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = path;
    }

    /// <summary>The file's length now; read again on each call.</summary>
    public long Length => new FileInfo(_path).Length;

    /// <summary>Opens the file for reading, shared with writers and deleters.</summary>
    /// <exception cref="ObjectDisposedException">The source has been disposed.</exception>
    public Stream OpenRead()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    /// <summary>Deletes the file. A file that cannot be deleted now is left behind; disposing twice does nothing more.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            // Left behind: the file is in the temp area of this program.
        }
        catch (UnauthorizedAccessException)
        {
            // Left behind, as for IOException.
        }
    }
}
