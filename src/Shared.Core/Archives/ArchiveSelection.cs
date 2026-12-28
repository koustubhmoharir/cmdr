namespace Shared.Core;

/// <summary>A selected pending addition: its entry, the file on disk it is read from, and the size that the disk had when it was selected.</summary>
internal sealed record ArchiveAddedSelection(ArchiveEntry Entry, string DiskPath, long Size);

/// <summary>
/// The entries that are copied out of an archive: the chosen paths and what is below them, as the extraction places them. It holds the
/// archive's store, so the archive can be read until the selection is disposed, even when its document is closed in the meantime.
/// </summary>
/// <remarks>
/// Several selected entries of one file are written once: the first is the file, and the others are hard links to it. A link is copied as it
/// is, and the planner of the extraction refuses it when it would leave the folder that the selection is copied to.
/// </remarks>
public sealed class ArchiveSelection : IDisposable
{
    private readonly ArchiveStore _store;
    private readonly IReadOnlyList<ArchiveEntry> _ahead;
    private readonly IReadOnlyDictionary<ContentKey, ArchiveEntry> _files;
    private readonly IReadOnlyList<ArchiveEntry> _hardLinks;
    private readonly IReadOnlyList<ArchiveAddedSelection> _added;
    private bool _disposed;

    private ArchiveSelection(
        ArchiveStore store,
        string baseFolder,
        int count,
        IReadOnlyList<ArchiveEntry> ahead,
        IReadOnlyDictionary<ContentKey, ArchiveEntry> files,
        IReadOnlyList<ArchiveEntry> hardLinks,
        IReadOnlyList<ArchiveAddedSelection> added)
    {
        _store = store;
        BaseFolder = baseFolder;
        Count = count;
        _ahead = ahead;
        _files = files;
        _hardLinks = hardLinks;
        _added = added;
    }

    /// <summary>The number of selected paths, after the paths that lie inside another selected path are dropped.</summary>
    public int Count { get; }

    /// <summary>The folder that the names of the entries are relative to. Empty for the root of the archive.</summary>
    internal string BaseFolder { get; }

    /// <summary>
    /// The counts of the selection, made by the planner over the same entries that <see cref="OpenReader"/> gives, so that the two agree.
    /// The content is not read.
    /// </summary>
    internal ArchiveContents Scan(bool caseInsensitive)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var planner = ArchivePlanner.ForScan(_store.Format, caseInsensitive);
        foreach (ArchiveEntry entry in _ahead.Concat(_files.Values).Concat(_hardLinks).Concat(_added.Select(added => added.Entry)))
        {
            planner.Plan(entry);
        }

        return planner.Summarize(_store.Format);
    }

    /// <summary>The entries to extract, in the order an extraction needs them. Its content is read from the archive, not from memory.</summary>
    internal IArchiveReader OpenReader(CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ArchiveSelectionReader(_store, cancellation, _ahead, _files, _hardLinks, _added);
    }

    /// <summary>Gives back the selection's reference to the archive. Its entries can no longer be read.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.Release();
    }

    /// <summary>Builds the selection. The store must already be referenced for it, and it is given back when this throws.</summary>
    internal static ArchiveSelection Create(ArchiveListing listing, ArchiveStore store, string baseFolder, IReadOnlyList<string> paths)
    {
        try
        {
            return Build(listing, store, baseFolder, paths);
        }
        catch
        {
            store.Release();
            throw;
        }
    }

    private static ArchiveSelection Build(ArchiveListing listing, ArchiveStore store, string baseFolder, IReadOnlyList<string> paths)
    {
        if (baseFolder.Length > 0 && listing.Find(baseFolder) is not { Kind: ArchiveNodeKind.Folder })
        {
            throw new ArgumentException($"'{baseFolder}' is not a folder of the archive.", nameof(baseFolder));
        }

        var chosen = new HashSet<string>(PathComparison.Comparer);
        foreach (string path in paths)
        {
            if (!IsBelow(path, baseFolder))
            {
                throw new ArgumentException($"'{path}' is not below the folder '{baseFolder}'.", nameof(paths));
            }

            ArchiveNode node = listing.Find(path) ?? throw new ArgumentException($"'{path}' is not an entry of the archive.", nameof(paths));
            if (node.Change != ArchiveChange.Deleted)
            {
                chosen.Add(path);
            }
        }

        var tops = chosen.Where(path => !HasChosenAncestor(path, chosen)).Order(StringComparer.Ordinal).ToList();
        var included = new List<ArchiveNode>();
        foreach (string top in tops)
        {
            ArchiveNode node = listing.Find(top)!;
            included.Add(node);
            if (node.Kind == ArchiveNodeKind.Folder)
            {
                AddBelow(listing, node, included);
            }
        }

        var primaries = new Dictionary<ContentKey, ArchiveNode>();
        foreach (ArchiveNode node in included)
        {
            if (node.Kind == ArchiveNodeKind.File && !node.IsHardLink && node.DiskPath is null)
            {
                primaries[node.Content!.Value] = node;
            }
        }

        // A file whose own entry is not selected is written by its first selected hard link, which then holds the content.
        foreach (ArchiveNode node in included)
        {
            if (node.IsHardLink)
            {
                primaries.TryAdd(node.Content!.Value, node);
            }
        }

        var folders = new List<ArchiveEntry>();
        var links = new List<ArchiveEntry>();
        var files = new Dictionary<ContentKey, ArchiveEntry>();
        var hardLinks = new List<ArchiveEntry>();
        var added = new List<ArchiveAddedSelection>();
        foreach (ArchiveNode node in included)
        {
            string name = RelativeName(node.Path, baseFolder);
            switch (node.Kind)
            {
                case ArchiveNodeKind.Folder:
                    folders.Add(new ArchiveEntry(name, ArchiveEntryKind.Directory, 0, node.ModifiedUtc, node.Mode));
                    break;

                case ArchiveNodeKind.Link:
                    links.Add(new ArchiveEntry(name, ArchiveEntryKind.SymbolicLink, node.Size ?? 0, node.ModifiedUtc, node.Mode, LinkName: node.LinkTarget));
                    break;

                // A pending addition's content is on disk, not in the archive. Its size is taken now, and checked when it is opened.
                case ArchiveNodeKind.File when node.DiskPath is { } disk:
                    added.Add(AddedFileOf(node, name, disk));
                    break;

                default:
                {
                    ContentKey key = node.Content!.Value;
                    ArchiveNode primary = primaries[key];
                    if (ReferenceEquals(primary, node))
                    {
                        files[key] = new ArchiveEntry(name, ArchiveEntryKind.File, node.Size ?? 0, node.ModifiedUtc, node.Mode);
                    }
                    else
                    {
                        hardLinks.Add(new ArchiveEntry(name, ArchiveEntryKind.HardLink, node.Size ?? 0, node.ModifiedUtc, node.Mode,
                            LinkName: RelativeName(primary.Path, baseFolder)));
                    }

                    break;
                }
            }
        }

        var ahead = new List<ArchiveEntry>(folders.Count + links.Count);
        ahead.AddRange(folders);
        ahead.AddRange(links);
        return new ArchiveSelection(store, baseFolder, tops.Count, ahead, files, hardLinks, added);
    }

    /// <summary>The selected pending addition, with its size as the disk has it now.</summary>
    private static ArchiveAddedSelection AddedFileOf(ArchiveNode node, string name, string disk)
    {
        if (!ArchiveAddition.IsRegularFile(disk))
        {
            throw new ArchiveException($"'{node.Name}' is gone, or is no longer a regular file, so it cannot be copied out.");
        }

        long size = new FileInfo(disk).Length;
        return new ArchiveAddedSelection(new ArchiveEntry(name, ArchiveEntryKind.File, size, node.ModifiedUtc, node.Mode), disk, size);
    }

    /// <summary>Adds every entry below a folder, parents first, leaving out what is deleted and what is below it.</summary>
    private static void AddBelow(ArchiveListing listing, ArchiveNode folder, List<ArchiveNode> included)
    {
        var skipped = new HashSet<string>(PathComparison.Comparer);
        foreach (ArchiveNode node in listing.Below(folder.Path))
        {
            if (node.Change == ArchiveChange.Deleted || skipped.Contains(ParentOf(node.Path)))
            {
                if (node.Kind == ArchiveNodeKind.Folder)
                {
                    skipped.Add(node.Path);
                }

                continue;
            }

            included.Add(node);
        }
    }

    private static bool HasChosenAncestor(string path, HashSet<string> chosen)
    {
        for (string parent = ParentOf(path); parent.Length > 0; parent = ParentOf(parent))
        {
            if (chosen.Contains(parent))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBelow(string path, string baseFolder)
    {
        if (baseFolder.Length == 0)
        {
            return path.Length > 0;
        }

        return path.Length > baseFolder.Length
            && path[baseFolder.Length] == '/'
            && PathComparison.Comparer.Equals(path[..baseFolder.Length], baseFolder);
    }

    private static string RelativeName(string path, string baseFolder) =>
        baseFolder.Length == 0 ? path : path[(baseFolder.Length + 1)..];

    private static string ParentOf(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }
}
