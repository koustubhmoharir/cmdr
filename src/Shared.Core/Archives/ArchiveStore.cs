namespace Shared.Core;

/// <summary>The length and the last write time of an archive's file, taken before the archive is read, so that a change on disk is seen.</summary>
internal readonly record struct ArchiveStamp(long Length, DateTime LastWriteUtc);

/// <summary>
/// One opened archive: its path, its format and a stamp of its file. A compressed tar is unpacked once to a plain tar in a temporary folder,
/// and read from there. Everything else is read from the archive itself, after a check that the file has not changed.
/// </summary>
/// <remarks>
/// The store is reference counted. The document holds one reference, and each selection and open content stream holds another until it is
/// disposed. The last release removes the temporary folder. A reference cannot be taken after that, since the content is gone.
/// </remarks>
internal sealed class ArchiveStore
{
    private readonly object _gate = new();
    private readonly ArchiveStamp _stamp;
    private ArchiveSpillFolder? _spill;
    private int _references = 1;

    private ArchiveStore(string filePath, ArchiveFormat format, string workingPath, ArchiveStamp stamp, ArchiveSpillFolder? spill)
    {
        FilePath = filePath;
        Format = format;
        WorkingPath = workingPath;
        _stamp = stamp;
        _spill = spill;
        IsSpilled = spill is not null;
    }

    /// <summary>The archive's file, as it was given.</summary>
    internal string FilePath { get; }

    /// <summary>The format of the archive, outside any compression.</summary>
    internal ArchiveFormat Format { get; }

    /// <summary>The file that contents are read from: the archive itself, or the plain tar of a compressed one.</summary>
    internal string WorkingPath { get; }

    /// <summary>The format of <see cref="WorkingPath"/>. A compressed tar is read as the plain tar it holds.</summary>
    internal ArchiveFormat WorkingFormat => IsSpilled ? ArchiveFormat.Tar : Format;

    /// <summary>Whether the contents are read from a temporary copy. Such contents do not change when the archive does.</summary>
    internal bool IsSpilled { get; }

    /// <summary>The name of the archive's file, for messages.</summary>
    internal string FileName => System.IO.Path.GetFileName(FilePath);

    /// <summary>
    /// Opens the archive's stamp and format, and for a compressed tar unpacks it to the temporary folder. The stamp is taken first, so that a
    /// change made while the archive is read is seen later.
    /// </summary>
    /// <param name="filePath">The archive's file.</param>
    /// <param name="cancellation">Stops the unpacking.</param>
    /// <param name="spillParent">The folder for the temporary folder, or null for <see cref="ArchiveSpillFolder.DefaultParent"/>.</param>
    /// <exception cref="ArchiveException">The file is not an archive that termex reads, or it is damaged.</exception>
    /// <exception cref="IOException">The file or the temporary folder cannot be read or written.</exception>
    internal static ArchiveStore Open(string filePath, CancellationToken cancellation, string? spillParent)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists)
        {
            throw new FileNotFoundException($"'{System.IO.Path.GetFileName(filePath)}' is not there.", filePath);
        }

        var stamp = new ArchiveStamp(info.Length, info.LastWriteTimeUtc);
        ArchiveFormat format = ArchiveOpener.Detect(filePath);
        if (!IsCompressedTar(format))
        {
            return new ArchiveStore(filePath, format, filePath, stamp, spill: null);
        }

        ArchiveSpillFolder spill = ArchiveSpillFolder.Create(spillParent ?? ArchiveSpillFolder.DefaultParent);
        try
        {
            string tar = System.IO.Path.Join(spill.Folder, "archive.tar");
            ArchiveOpener.WriteTar(format, filePath, tar, cancellation);
            return new ArchiveStore(filePath, format, tar, stamp, spill);
        }
        catch
        {
            spill.Dispose();
            throw;
        }
    }

    /// <summary>Takes one reference. Each reference is given back once by <see cref="Release"/>.</summary>
    /// <exception cref="ObjectDisposedException">The last reference was given back, so the contents are gone.</exception>
    internal ArchiveStore Acquire()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_references == 0, this);
            _references++;
        }

        return this;
    }

    /// <summary>Gives back one reference. The last one removes the temporary folder.</summary>
    internal void Release()
    {
        ArchiveSpillFolder? spill = null;
        lock (_gate)
        {
            if (_references == 0)
            {
                return;
            }

            _references--;
            if (_references == 0)
            {
                spill = _spill;
                _spill = null;
            }
        }

        spill?.Dispose();
    }

    /// <summary>Whether the file has changed, or is gone, since the stamp was taken.</summary>
    internal bool ChangedOnDisk()
    {
        var info = new FileInfo(FilePath);
        info.Refresh();
        return !info.Exists || info.Length != _stamp.Length || info.LastWriteTimeUtc != _stamp.LastWriteUtc;
    }

    /// <summary>
    /// Refuses to read an archive that changed on disk since it was opened. A copy that is read from a temporary folder does not change, so
    /// nothing is checked for it.
    /// </summary>
    /// <exception cref="ArchiveException">The archive changed, and it must be refreshed.</exception>
    internal void RequireUnchanged()
    {
        if (!IsSpilled && ChangedOnDisk())
        {
            throw Changed();
        }
    }

    /// <summary>The error for a read that finds that the archive changed.</summary>
    internal ArchiveException Changed() =>
        new($"'{FileName}' changed on disk since it was opened. Refresh to read it again.");

    private static bool IsCompressedTar(ArchiveFormat format) =>
        format is ArchiveFormat.TarGzip or ArchiveFormat.TarXz or ArchiveFormat.TarBzip2 or ArchiveFormat.TarZstd;
}
