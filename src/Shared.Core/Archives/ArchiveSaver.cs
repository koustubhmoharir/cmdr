using System.IO.Compression;

namespace Shared.Core;

/// <summary>
/// The archive's file changed on disk after it was opened, so a save must not replace it. The tab refreshes the archive and the caller can tell
/// this case apart from other failures, since it derives from <see cref="ArchiveException"/>, and is caught before it.
/// </summary>
public sealed class ArchiveChangedException : ArchiveException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message for the user.</param>
    public ArchiveChangedException(string message) : base(message)
    {
    }
}

/// <summary>
/// The paths whose entries are dropped when an archive is saved: each removed or replaced path, with everything below it. An entry is dropped
/// when its own path, or a folder above it, is in the set. An entry without a usable path is never dropped.
/// </summary>
internal sealed class ArchiveDrops(IEnumerable<string> paths)
{
    private readonly HashSet<string> _paths = new(paths, PathComparison.Comparer);

    /// <summary>Whether the entry with this name, as the archive has it, is dropped.</summary>
    internal bool DropsEntry(string rawName, bool backslashSeparates)
    {
        ArchivePath.Parsed parsed = ArchivePath.Parse(rawName, backslashSeparates);
        return parsed.Refusal is null && parsed.Parts.Count > 0 && DropsKey(string.Join('/', parsed.Parts));
    }

    /// <summary>Whether the path, or a folder above it, is dropped.</summary>
    internal bool DropsKey(string key)
    {
        for (string current = key; ; current = ArchivePaths.Parent(current))
        {
            if (_paths.Contains(current))
            {
                return true;
            }

            if (current.Length == 0)
            {
                return false;
            }
        }
    }
}

/// <summary>
/// How far a save is. While <paramref name="Checking"/> is false the new archive is written, and <paramref name="Done"/> of
/// <paramref name="Total"/> bytes of content are in it. Then it is read back, which has no measure, so both are zero.
/// </summary>
public readonly record struct ArchiveSaveProgress(bool Checking, long Done, long Total);

/// <summary>
/// The blocking part of a save. It is made on the UI thread from the document's state, and run on a worker thread. It holds the archive open
/// until it is disposed, so the snapshot stays readable. Nothing is changed in the archive until <see cref="Run"/> has checked the new file.
/// </summary>
public sealed class ArchiveSave : IDisposable
{
    private readonly ArchiveDocument _owner;
    private readonly ArchiveStore _store;
    private readonly ArchiveListing _baseListing;
    private readonly ArchiveEdits _edits;
    private readonly int _generation;
    private bool _disposed;

    /// <summary>Puts the new archive in the place of the old one. A test replaces it to fail part way.</summary>
    internal Action<string, Action<Stream>> ReplaceArchive { get; set; } = (path, write) => AtomicFile.WriteExact(path, write);

    internal ArchiveSave(ArchiveDocument owner, ArchiveStore store, ArchiveListing baseListing, ArchiveEdits edits, int generation)
    {
        _owner = owner;
        _store = store;
        _baseListing = baseListing;
        _edits = edits;
        _generation = generation;
    }

    /// <summary>
    /// Writes the new archive in a temporary folder, reads it back and compares it with the tree that is expected. Then the archive's file is
    /// replaced, when it has not changed on disk. It blocks, so it runs on a worker thread. The result is adopted by the document on its own
    /// thread; a result that is not adopted is disposed.
    /// </summary>
    /// <param name="progress">
    /// Reports the writing, and once that the check has begun, or null. It is called on this thread, very often while writing.
    /// </param>
    /// <param name="cancellation">Stops the save. A cancel before the replacement changes nothing.</param>
    /// <exception cref="ArchiveChangedException">The archive changed on disk since it was opened, so it must be refreshed first.</exception>
    /// <exception cref="ArchiveException">
    /// The new archive does not hold what was expected, or a file that is added cannot be read. Or the replacement failed and left the
    /// archive damaged; the message then names the copy of the new archive that is kept.
    /// </exception>
    /// <exception cref="OperationCanceledException">The save was cancelled.</exception>
    /// <exception cref="IOException">The archive or the temporary folder cannot be written.</exception>
    public ArchiveSaveResult Run(Action<ArchiveSaveProgress>? progress, CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ArchiveSaver.Save(_owner, _store, _baseListing, _edits, _generation, ReplaceArchive, progress, cancellation);
    }

    /// <summary>Gives back the snapshot's reference to the archive. It is idempotent.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.Release();
    }
}

/// <summary>
/// The new archive, written and checked, and not yet in place of the old one's entries. <see cref="ArchiveDocument.Adopt(ArchiveSaveResult)"/>
/// takes it over; a result that is not adopted removes its temporary files when it is disposed.
/// </summary>
public sealed class ArchiveSaveResult : IDisposable
{
    private readonly ArchiveDocument _owner;
    private readonly int _generation;
    private readonly PrivateTempFolder _folder;
    private readonly string _path;
    private readonly ArchiveStamp _stamp;
    private ArchiveStore? _store;

    internal ArchiveSaveResult(
        ArchiveDocument owner,
        int generation,
        ArchiveStore store,
        ArchiveListing listing,
        PrivateTempFolder folder,
        string path,
        ArchiveStamp stamp)
    {
        _owner = owner;
        _generation = generation;
        _store = store;
        Listing = listing;
        _folder = folder;
        _path = path;
        _stamp = stamp;
    }

    /// <summary>The tree of the saved archive, read back from the file that replaced the old one.</summary>
    internal ArchiveListing Listing { get; }

    internal bool BelongsTo(ArchiveDocument document, int generation) => ReferenceEquals(_owner, document) && _generation == generation && _store is not null;

    /// <summary>
    /// Gives the store of the saved archive to the document. The store now reads the archive's file, and the temporary folder of the save is
    /// removed, since the file is in place.
    /// </summary>
    internal ArchiveStore TakeStore()
    {
        ArchiveStore store = _store ?? throw new InvalidOperationException("The result was already adopted or disposed.");
        _store = null;
        store.Retarget(_path, _stamp);
        _folder.Dispose();
        return store;
    }

    /// <summary>Removes the temporary files, and gives back the store when it was not adopted. It is idempotent.</summary>
    public void Dispose()
    {
        _store?.Release();
        _store = null;
        _folder.Dispose();
    }
}

/// <summary>The save itself: the rewrite of the archive, the check of the new file, and its place in the file system.</summary>
internal static class ArchiveSaver
{
    /// <summary>The offset at which a 32-bit field of a zip is too small. It is only lowered by a test.</summary>
    internal const long Zip32Limit = 0xFFFFFFFF;

    /// <summary>The reason an archive cannot be changed, as a sentence for the user, or null when it can.</summary>
    /// <exception cref="IOException">The archive cannot be read.</exception>
    internal static string? ReadOnlyReasonOf(ArchiveStore store)
    {
        try
        {
            switch (store.Format)
            {
                case ArchiveFormat.Zip:
                    ZipLayout.Read(store.WorkingPath, ZipNames(store.WorkingPath));
                    return null;

                case ArchiveFormat.Tar:
                case ArchiveFormat.TarGzip:
                    TarLayout.Read(store.WorkingPath);
                    return null;

                default:
                    return $"This is a {DescribeFormat(store.Format)} archive, which termex cannot change yet. Only zip, tar and tar.gz archives can be changed.";
            }
        }
        catch (LayoutRefusedException ex)
        {
            return $"This archive {ex.Reason}, so termex cannot change it.";
        }
        catch (InvalidDataException)
        {
            return "This archive's list of entries cannot be read again, so termex cannot change it.";
        }
    }

    internal static ArchiveSaveResult Save(
        ArchiveDocument owner,
        ArchiveStore store,
        ArchiveListing baseListing,
        ArchiveEdits edits,
        int generation,
        Action<string, Action<Stream>> replace,
        Action<ArchiveSaveProgress>? progress,
        CancellationToken cancellation)
    {
        RequireUnchanged(store);

        // The added files are read again, since they may have been edited since they were added. The tree that is expected is made from them.
        ArchiveEdits current = RefreshAdded(edits);
        ArchiveListing expected = ArchiveListing.Apply(baseListing, current);
        var drops = new ArchiveDrops(current.DroppedPaths(baseListing));
        PrivateTempFolder folder = ArchiveSpillFolder.Create(store.SpillParent);
        ArchiveStore? verified = null;
        try
        {
            string written = Path.Join(folder.Folder, "new-archive" + ExtensionOf(store.Format));
            Action<long, long>? writing = progress is null ? null : (done, total) => progress(new ArchiveSaveProgress(false, done, total));
            Write(store, drops, keys => AddedItems(current, expected, keys), written, writing, cancellation);

            // The new file is complete and closed here. Reading it back takes as long as the archive is large, so it is told apart.
            progress?.Invoke(new ArchiveSaveProgress(true, 0, 0));
            verified = ArchiveStore.Open(written, cancellation, store.SpillParent);
            ArchiveListing saved = ArchiveListing.Build(verified, cancellation);
            RequireSameTree(expected, saved, store.FileName);

            RequireUnchanged(store);

            // A cancel that came during the check, after its last read, still changes nothing.
            cancellation.ThrowIfCancellationRequested();
            ArchiveStamp? before = ArchiveStore.StampOf(store.FilePath);
            try
            {
                replace(store.FilePath, stream =>
                {
                    using var source = new FileStream(written, FileMode.Open, FileAccess.Read, FileShare.Read);
                    source.CopyTo(stream);
                });
            }
            catch (Exception ex) when (!IsAsBefore(store.FilePath, before))
            {
                // A replacement in place failed part way, so the new archive is now the only good copy.
                throw KeepNewArchive(store, folder, written, ex);
            }

            ArchiveStamp stamp = ArchiveStore.StampOf(store.FilePath)
                ?? throw new IOException($"'{store.FileName}' is not there after it was saved.");
            return new ArchiveSaveResult(owner, generation, verified, saved, folder, store.FilePath, stamp);
        }
        catch
        {
            verified?.Release();
            folder.Dispose();
            throw;
        }
    }

    /// <summary>Whether the archive's file is still what it was. A file whose state cannot be read counts as changed.</summary>
    private static bool IsAsBefore(string path, ArchiveStamp? before)
    {
        try
        {
            return ArchiveStore.StampOf(path) == before;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps the new archive for the user after the old one was damaged: it is moved, under the archive's name, into a folder of its own
    /// that nothing removes. When it cannot be moved, its temporary folder stays. Returns the error that says where it is.
    /// </summary>
    private static ArchiveException KeepNewArchive(ArchiveStore store, PrivateTempFolder folder, string written, Exception cause)
    {
        string kept;
        try
        {
            kept = Path.Join(ArchiveSpillFolder.CreateKept(store.SpillParent), store.FileName);
            File.Move(written, kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            folder.Keep();
            kept = written;
        }

        GiveKept(Path.GetDirectoryName(kept)!);
        return new ArchiveException(
            $"'{store.FileName}' could not be written, and the archive on disk is damaged: {cause.Message} The new archive is complete, and is kept at '{kept}'.",
            cause);
    }

    // Run by sudo, the kept folder would be readable for root only.
    private static void GiveKept(string folder)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            FolderUser.BySudo()?.GiveFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is still kept, for root.
        }
    }

    /// <summary>
    /// Writes the new archive. <paramref name="addedFor"/> is given the keys of the paths that the archive keeps, and returns the items to add
    /// after them.
    /// </summary>
    private static void Write(
        ArchiveStore store,
        ArchiveDrops drops,
        Func<IReadOnlySet<string>, IReadOnlyList<ArchiveAddedItem>> addedFor,
        string written,
        Action<long, long>? progress,
        CancellationToken cancellation)
    {
        switch (store.Format)
        {
            case ArchiveFormat.Zip:
            {
                string[] names = ZipNames(store.WorkingPath);
                ZipLayout layout = ReadLayoutOrFail(() => ZipLayout.Read(store.WorkingPath, names));
                var keep = new bool[names.Length];
                var keptKeys = new HashSet<string>(PathComparison.Comparer);
                for (int i = 0; i < names.Length; i++)
                {
                    keep[i] = !drops.DropsEntry(names[i], backslashSeparates: true);
                    if (keep[i] && ArchivePath.KeyOf(names[i], backslashSeparates: true) is { } key)
                    {
                        keptKeys.Add(key);
                    }
                }

                ZipRewriter.Write(store.WorkingPath, layout, keep, addedFor(keptKeys), written, Zip32Limit, progress, cancellation);
                return;
            }

            case ArchiveFormat.Tar:
            case ArchiveFormat.TarGzip:
            {
                TarLayout layout = ReadLayoutOrFail(() => TarLayout.Read(store.WorkingPath));
                using var output = new FileStream(written, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                if (store.Format == ArchiveFormat.Tar)
                {
                    TarRewriter.Write(store.WorkingPath, layout, drops, addedFor, output, progress, cancellation);
                    return;
                }

                // The tar is compressed as it is written, so that the progress is true for the compression too.
                using var gzip = new GZipStream(output, CompressionLevel.Optimal);
                TarRewriter.Write(store.WorkingPath, layout, drops, addedFor, gzip, progress, cancellation);
                return;
            }

            default:
                throw new ArchiveException($"termex cannot change a {DescribeFormat(store.Format)} archive.");
        }
    }

    /// <summary>
    /// Reads size, time and mode of each added file again, since it may have changed since it was added. A file that is gone, or is no longer
    /// a regular file, fails the save and is named.
    /// </summary>
    private static ArchiveEdits RefreshAdded(ArchiveEdits edits)
    {
        ArchiveEdits current = edits;
        foreach (ArchiveAddedItem item in edits.Added.Values)
        {
            if (item.Kind != ArchiveNodeKind.File)
            {
                continue;
            }

            if (!ArchiveAddition.IsRegularFile(item.DiskPath))
            {
                throw new ArchiveException($"'{ArchivePaths.NameOf(item.Path)}' is gone, or is no longer a regular file, so nothing was saved.");
            }

            var info = new FileInfo(item.DiskPath);
            UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(item.DiskPath);
            current = current.WithAdded(item with { Size = info.Length, ModifiedUtc = info.LastWriteTimeUtc, Mode = mode });
        }

        return current;
    }

    /// <summary>
    /// The items to add after the kept entries, in path order: the pending additions, and a folder for each folder of the expected tree that
    /// has nothing left in it and is not kept as an entry of its own. Such a folder is written, so that the tree the document shows is saved.
    /// </summary>
    private static IReadOnlyList<ArchiveAddedItem> AddedItems(ArchiveEdits edits, ArchiveListing expected, IReadOnlySet<string> keptKeys)
    {
        var items = edits.Added.Values.ToList();
        foreach (ArchiveNode node in expected.Below(string.Empty))
        {
            if (node.Kind == ArchiveNodeKind.Folder
                && node.Change == ArchiveChange.None
                && !keptKeys.Contains(node.Path)
                && !expected.Children(node.Path).Any(child => child.Change != ArchiveChange.Deleted))
            {
                items.Add(new ArchiveAddedItem(node.Path, string.Empty, ArchiveNodeKind.Folder, 0, node.ModifiedUtc, node.Mode, null));
            }
        }

        return items.OrderBy(item => item.Path, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Compares the tree that was expected with the one read back: the same paths, kinds, sizes of files and targets of links. Deleted entries
    /// are not expected; the entries that the planner refuses are not in either tree.
    /// </summary>
    private static void RequireSameTree(ArchiveListing expected, ArchiveListing saved, string name)
    {
        var wanted = new Dictionary<string, ArchiveNode>(PathComparison.Comparer);
        foreach (ArchiveNode node in expected.Below(string.Empty).Where(node => node.Change != ArchiveChange.Deleted))
        {
            wanted[node.Path] = node;
        }

        int count = 0;
        foreach (ArchiveNode actual in saved.Below(string.Empty))
        {
            count++;
            if (!wanted.TryGetValue(actual.Path, out ArchiveNode? node) || node.Kind != actual.Kind
                || (node.Kind == ArchiveNodeKind.File && node.Size != actual.Size)
                || (node.Kind == ArchiveNodeKind.Link && node.LinkTarget != actual.LinkTarget))
            {
                throw Mismatch(name, $"'{actual.Path}' is not what was expected");
            }
        }

        if (count != wanted.Count)
        {
            throw Mismatch(name, "it does not hold the expected entries");
        }
    }

    private static ArchiveException Mismatch(string name, string detail) =>
        new($"'{name}' was not changed: the new archive {detail}, so the old archive was kept.");

    /// <summary>The archive must not have changed since it was opened. The save fails with a distinct error, so that the tab can refresh.</summary>
    private static void RequireUnchanged(ArchiveStore store)
    {
        if (store.ChangedOnDisk())
        {
            throw new ArchiveChangedException($"'{store.FileName}' changed on disk since it was opened. Refresh to read it again, and check the changes before saving.");
        }
    }

    private static T ReadLayoutOrFail<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (LayoutRefusedException ex)
        {
            throw new ArchiveException($"This archive {ex.Reason}, so termex cannot change it.", ex);
        }
    }

    /// <summary>The names of the entries as the zip library lists them, in the order of the central directory.</summary>
    private static string[] ZipNames(string path)
    {
        using ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(path);
        return zip.Entries.Select(entry => entry.FullName).ToArray();
    }

    private static string ExtensionOf(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip => ".zip",
        ArchiveFormat.TarGzip => ".tar.gz",
        _ => ".tar",
    };

    private static string DescribeFormat(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip => "zip",
        ArchiveFormat.Tar => "tar",
        ArchiveFormat.TarGzip => "tar.gz",
        ArchiveFormat.SevenZip => "7z",
        ArchiveFormat.Rar => "rar",
        ArchiveFormat.TarXz => "tar.xz",
        ArchiveFormat.TarBzip2 => "tar.bz2",
        _ => "tar.zst",
    };
}
