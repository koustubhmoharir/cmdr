using Shared.Core;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// The entries of an archive as the browser's list shows them. An entry's full path is the archive's path joined with the entry's path, so the list
/// can name the entries as it names files, and <see cref="EntryPathOf"/> maps a full path back. This is the one place that maps between the two.
/// </summary>
internal static class ArchiveEntries
{
    /// <summary>The full path of an entry: the archive's path, then the entry's path with the platform's separators.</summary>
    /// <param name="archive">The archive's file.</param>
    /// <param name="entry">The entry's path in the archive, with '/' between its parts. Empty for the root.</param>
    internal static string FullPathOf(string archive, string entry) =>
        entry.Length == 0 ? archive : archive + Path.DirectorySeparatorChar + entry.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>The path of an entry in the archive, from its full path. The archive's own path gives the empty path, the root.</summary>
    /// <param name="archive">The archive's file.</param>
    /// <param name="fullPath">A full path, as <see cref="FullPathOf"/> made it.</param>
    internal static string EntryPathOf(string archive, string fullPath)
    {
        if (fullPath.Length <= archive.Length) return string.Empty;
        return fullPath[(archive.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>The list's entry for a node of the archive: its name, its full path, its size and its local modified time, and its permissions.</summary>
    /// <param name="archive">The archive's file.</param>
    /// <param name="node">The node, which is not the root.</param>
    internal static FolderEntry Of(string archive, ArchiveNode node)
    {
        DateTime? modified = node.ModifiedUtc is { } utc ? DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime() : null;
        bool folder = node.Kind == ArchiveNodeKind.Folder;
        long? size = folder ? null : node.Size;
        string? permissions = node.Mode is { } mode
            ? FileDetailsReader.PermissionText(TypeBits(node.Kind) | ((uint)mode & 0xFFF), node.Kind == ArchiveNodeKind.Link)
            : null;
        return new FolderEntry(node.Name, FullPathOf(archive, node.Path), folder, node.Kind == ArchiveNodeKind.Link, size, modified)
        {
            Link = node.Kind == ArchiveNodeKind.Link ? EntryLink.Link : EntryLink.None,
            Details = new FileDetails(permissions, null, null),
        };
    }

    // The type bits of a node's kind, as a mode carries them, so that FileDetailsReader shows the type letter of the entry.
    private static uint TypeBits(ArchiveNodeKind kind) => kind switch
    {
        ArchiveNodeKind.Folder => 0x4000u,
        ArchiveNodeKind.Link => 0xA000u,
        _ => 0x8000u,
    };
}

/// <summary>
/// The folders of an archive, as a <see cref="FileListSource"/>: the archive's listing, with its top at the archive's file. The listing keeps the archive
/// open, so the source is valid while its document is. It reads nothing from the disk.
/// </summary>
/// <remarks>
/// Every change of the archive makes a new listing. It is put into the source that the list already has, so that the list keeps its folder, cursor,
/// marks, sort and find.
/// </remarks>
internal sealed class ArchiveSource : FileListSource
{
    // Read by the searches and the previews on worker threads, while the UI thread replaces it.
    private volatile ArchiveListing _listing;

    /// <param name="archive">The archive's file, which is the top of the list.</param>
    /// <param name="listing">The entries of the archive, as the document holds them.</param>
    internal ArchiveSource(string archive, ArchiveListing listing)
        : base(archive)
    {
        _listing = listing;
        Search = new ArchiveCandidates(this);
    }

    /// <summary>The entries shown. The list reads them again when it is refreshed.</summary>
    internal ArchiveListing Listing
    {
        get => _listing;
        set => _listing = value;
    }

    /// <inheritdoc/>
    public override IFileCandidateSource Search { get; }

    /// <inheritdoc/>
    public override FolderContents Read(string folder, CancellationToken cancellation)
    {
        string entry = EntryPathOf(folder);
        if (!Exists(folder))
        {
            return new FolderContents(folder, [], $"{Path.GetFileName(folder)} is not a folder of the archive.");
        }

        var entries = _listing.Children(entry).Select(node => ArchiveEntries.Of(Root, node)).ToList();
        return new FolderContents(folder, entries, null);
    }

    /// <inheritdoc/>
    public override bool Exists(string folder)
    {
        if (SameAsRoot(folder)) return true;
        return _listing.Find(EntryPathOf(folder)) is { Kind: ArchiveNodeKind.Folder };
    }

    // The path in the archive of a full path under the root. The root is the empty path.
    internal string EntryPathOf(string fullPath) => ArchiveEntries.EntryPathOf(Root, fullPath);

    private bool SameAsRoot(string folder) => folder.TrimEnd(Path.DirectorySeparatorChar).Length == Root.TrimEnd(Path.DirectorySeparatorChar).Length;

    // The entries below a folder of the archive, for a name find. The listing is complete, so each entry is one that exists; an excluded folder's
    // entries are left out, as the search expects them to be.
    private sealed class ArchiveCandidates(ArchiveSource source) : IFileCandidateSource
    {
        public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation)
        {
            string entry = source.EntryPathOf(folder);
            foreach (ArchiveNode node in source._listing.Below(entry))
            {
                cancellation.ThrowIfCancellationRequested();
                FolderEntry found = ArchiveEntries.Of(source.Root, node);
                if (excludedFolders.Any(excluded => found.FullPath.StartsWith(excluded + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                {
                    continue;
                }

                yield return found;
            }
        }
    }
}
