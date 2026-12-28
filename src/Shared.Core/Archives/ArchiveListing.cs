namespace Shared.Core;

/// <summary>
/// The tree of an archive as the extraction would place it: the entries that <see cref="ArchivePlanner"/> accepts, with the folders that
/// exist only as parts of paths. Entries that are refused are not in the tree; they are listed in <see cref="Refused"/>. Immutable, so it can
/// be read on any thread. It keeps its store open, so its contents can be read until the document is closed.
/// </summary>
public sealed class ArchiveListing
{
    private readonly ArchiveStore _store;
    private readonly Dictionary<string, ArchiveNode> _nodes;
    private readonly Dictionary<string, List<ArchiveNode>> _children;

    private ArchiveListing(
        ArchiveStore store,
        Dictionary<string, ArchiveNode> nodes,
        Dictionary<string, List<ArchiveNode>> children,
        int fileCount,
        long totalSize,
        IReadOnlyList<ArchiveRefusal> refused)
    {
        _store = store;
        _nodes = nodes;
        _children = children;
        FileCount = fileCount;
        TotalSize = totalSize;
        Refused = refused;
    }

    /// <summary>The format of the archive.</summary>
    public ArchiveFormat Format => _store.Format;

    /// <summary>The number of files, hard links included, in the tree.</summary>
    public int FileCount { get; }

    /// <summary>The bytes of the content of the files in the tree. The sizes are only what the archive claims.</summary>
    public long TotalSize { get; }

    /// <summary>The entries that an extraction leaves out, with the reason for each.</summary>
    public IReadOnlyList<ArchiveRefusal> Refused { get; }

    /// <summary>The entry at a path, or null when there is none. The empty path is the root.</summary>
    public ArchiveNode? Find(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _nodes.GetValueOrDefault(path);
    }

    /// <summary>The entries directly in a folder, or none when the path is not a folder.</summary>
    public IReadOnlyList<ArchiveNode> Children(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return _children.TryGetValue(folder, out List<ArchiveNode>? list) ? list : Array.Empty<ArchiveNode>();
    }

    /// <summary>
    /// Every entry below a folder, parents before their children. It walks the tree with a stack, so a deep archive does not use the call stack.
    /// </summary>
    public IEnumerable<ArchiveNode> Below(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!_children.ContainsKey(folder))
        {
            yield break;
        }

        var stack = new Stack<ArchiveNode>();
        PushChildren(stack, folder);
        while (stack.Count > 0)
        {
            ArchiveNode node = stack.Pop();
            yield return node;
            if (node.Kind == ArchiveNodeKind.Folder)
            {
                PushChildren(stack, node.Path);
            }
        }
    }

    /// <summary>
    /// The content of a file, read from the archive. Reading it takes a forward pass over the archive up to the file, so a file late in a
    /// large archive takes as long as the archive does to pass.
    /// </summary>
    /// <param name="path">The path of a file in the archive. A hard link gives the content of the file it copies.</param>
    /// <param name="cancellation">Stops the reading.</param>
    /// <exception cref="ArgumentException">There is no file at the path.</exception>
    /// <exception cref="ArchiveException">The archive changed on disk, or it is damaged.</exception>
    public Stream OpenContent(string path, CancellationToken cancellation)
    {
        ArchiveNode node = Find(path) ?? throw new ArgumentException($"'{path}' is not an entry of the archive.", nameof(path));
        if (node.Kind != ArchiveNodeKind.File)
        {
            throw new ArgumentException($"'{path}' is not a file.", nameof(path));
        }

        if (node.DiskPath is { } disk)
        {
            return OpenAddedContent(path, disk, cancellation);
        }

        if (node.Content is not { } key)
        {
            throw new ArgumentException($"'{path}' is not a file.", nameof(path));
        }

        ArchiveStore store = _store.Acquire();
        ArchivePass? pass = null;
        try
        {
            pass = new ArchivePass(store, cancellation);
            if (pass.SeekTo(key).Kind != ArchiveEntryKind.File)
            {
                throw store.Changed();
            }

            return new ArchiveContentStream(pass, store);
        }
        catch
        {
            pass?.Dispose();
            store.Release();
            throw;
        }
    }

    /// <summary>
    /// The entries to copy out: each path, and everything below it when it is a folder. A path that lies inside another selected path is
    /// taken with that path. The names given to the extraction are relative to <paramref name="baseFolder"/>.
    /// </summary>
    /// <param name="baseFolder">The folder that the names are relative to, or the empty path for the root.</param>
    /// <param name="paths">Paths below the base folder, as the tab has them.</param>
    /// <exception cref="ArgumentException">A path is not below the base folder, or is not an entry of the archive.</exception>
    public ArchiveSelection Select(string baseFolder, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(baseFolder);
        ArgumentNullException.ThrowIfNull(paths);
        return ArchiveSelection.Create(this, _store.Acquire(), baseFolder, paths);
    }

    /// <summary>Reads the archive's entries once, from the store's file, and builds the tree from what the planner accepts.</summary>
    /// <exception cref="ArchiveException">The archive is damaged, or it is not one that termex reads.</exception>
    internal static ArchiveListing Build(ArchiveStore store, CancellationToken cancellation)
    {
        var planner = ArchivePlanner.ForScan(store.Format, ArchivePlanner.DefaultCaseInsensitive);
        var occurrences = new Dictionary<PlanNode, int>();
        using (OpenedArchive opened = ArchiveOpener.Open(store.WorkingPath, cancellation, forward: false))
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            ArchiveEntry? entry;
            while ((entry = opened.Reader.Next()) is not null)
            {
                cancellation.ThrowIfCancellationRequested();
                int occurrence = counts.TryGetValue(entry.RawName, out int seen) ? seen + 1 : 1;
                counts[entry.RawName] = occurrence;
                PlanResult result = planner.Plan(entry);
                if (result.Action == PlanAction.Accepted && result.Node!.Kind != ArchiveEntryKind.Directory)
                {
                    occurrences[result.Node] = occurrence;
                }
            }
        }

        var nodes = new Dictionary<string, ArchiveNode>(PathComparison.Comparer);
        var children = new Dictionary<string, List<ArchiveNode>>(PathComparison.Comparer);
        var root = new ArchiveNode(string.Empty, ArchiveNodeKind.Folder, null, null, null, null, null, isHardLink: false);
        nodes[string.Empty] = root;
        children[string.Empty] = [];
        int fileCount = 0;
        long totalSize = 0;
        foreach (PlanNode planned in planner.Placed)
        {
            ArchiveNode node = Make(planned, occurrences);
            nodes[node.Path] = node;
            if (node.Kind == ArchiveNodeKind.Folder)
            {
                children[node.Path] = [];
            }

            string parent = planned.Parts.Length == 1 ? string.Empty : string.Join('/', planned.Parts[..^1]);
            children[parent].Add(node);
            if (node.Kind == ArchiveNodeKind.File)
            {
                fileCount++;
                totalSize = node.Size is { } size && size > long.MaxValue - totalSize ? long.MaxValue : totalSize + (node.Size ?? 0);
            }
        }

        return new ArchiveListing(store, nodes, children, fileCount, totalSize, planner.Refusals.ToArray());
    }

    private static ArchiveNode Make(PlanNode planned, Dictionary<PlanNode, int> occurrences)
    {
        string path = planned.Key;
        switch (planned.Kind)
        {
            case ArchiveEntryKind.Directory:
                return new ArchiveNode(path, ArchiveNodeKind.Folder, null, planned.ModifiedUtc, planned.Mode, null, null, isHardLink: false);

            case ArchiveEntryKind.SymbolicLink:
                return new ArchiveNode(path, ArchiveNodeKind.Link, planned.Size, planned.ModifiedUtc, planned.Mode, planned.LinkTarget, null, isHardLink: false);

            case ArchiveEntryKind.HardLink:
            {
                // A hard link is a file with the content of the file it copies. That file was placed before it, so its occurrence is known.
                PlanNode source = planned.Source!;
                var content = new ContentKey(source.RawName, occurrences[source]);
                return new ArchiveNode(path, ArchiveNodeKind.File, planned.Size, planned.ModifiedUtc, planned.Mode, null, content, isHardLink: true);
            }

            default:
            {
                var content = new ContentKey(planned.RawName, occurrences[planned]);
                return new ArchiveNode(path, ArchiveNodeKind.File, planned.Size, planned.ModifiedUtc, planned.Mode, null, content, isHardLink: false);
            }
        }
    }

    /// <summary>
    /// The tree with the pending changes laid over the archive's own tree. A base entry at or under a removed path stays in the tree as
    /// deleted, until the save. An added item replaces the entry of its path. A removed folder that has added items below it is kept, and
    /// is shown as a folder without a change. The work is linear in the size of the tree.
    /// </summary>
    internal static ArchiveListing Apply(ArchiveListing baseListing, ArchiveEdits edits)
    {
        var keptFolders = new HashSet<string>(PathComparison.Comparer);
        foreach (string path in edits.Added.Keys)
        {
            string parent = ArchivePaths.Parent(path);
            while (parent.Length > 0 && keptFolders.Add(parent))
            {
                parent = ArchivePaths.Parent(parent);
            }
        }

        // The base entries in their own order, parents before children, then the added items that have no base entry.
        var ordered = new List<ArchiveNode>();
        var pending = new Stack<ArchiveNode>();
        PushBaseChildren(baseListing, pending, string.Empty);
        while (pending.Count > 0)
        {
            ArchiveNode node = pending.Pop();
            ordered.Add(Resolve(baseListing, edits, keptFolders, node));
            PushBaseChildren(baseListing, pending, node.Path);
        }

        foreach (string path in edits.Added.Keys.Order(StringComparer.Ordinal))
        {
            if (baseListing.Find(path) is null)
            {
                ordered.Add(AddedNode(baseListing, edits.Added[path], replaces: false));
            }
        }

        var nodes = new Dictionary<string, ArchiveNode>(PathComparison.Comparer);
        var children = new Dictionary<string, List<ArchiveNode>>(PathComparison.Comparer);
        ArchiveNode root = baseListing.Find(string.Empty)!;
        nodes[string.Empty] = root;
        children[string.Empty] = [];
        foreach (ArchiveNode node in ordered)
        {
            Attach(node, nodes, children);
        }

        int fileCount = 0;
        long totalSize = 0;
        foreach (ArchiveNode node in nodes.Values)
        {
            if (node.Kind == ArchiveNodeKind.File && node.Change != ArchiveChange.Deleted)
            {
                fileCount++;
                totalSize = node.Size is { } size && size > long.MaxValue - totalSize ? long.MaxValue : totalSize + (node.Size ?? 0);
            }
        }

        return new ArchiveListing(baseListing._store, nodes, children, fileCount, totalSize, baseListing.Refused);
    }

    private static void PushBaseChildren(ArchiveListing baseListing, Stack<ArchiveNode> stack, string folder)
    {
        if (baseListing._children.TryGetValue(folder, out List<ArchiveNode>? list))
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                stack.Push(list[i]);
            }
        }
    }

    private static ArchiveNode Resolve(ArchiveListing baseListing, ArchiveEdits edits, HashSet<string> keptFolders, ArchiveNode node)
    {
        if (edits.Added.ContainsKey(node.Path))
        {
            return AddedNode(baseListing, edits.Added[node.Path], replaces: true);
        }

        if (edits.IsRemoved(node.Path) && !(node.Kind == ArchiveNodeKind.Folder && keptFolders.Contains(node.Path)))
        {
            return new ArchiveNode(node.Path, node.Kind, node.Size, node.ModifiedUtc, node.Mode, node.LinkTarget, node.Content, node.IsHardLink)
            {
                Change = ArchiveChange.Deleted,
            };
        }

        return node;
    }

    private static ArchiveNode AddedNode(ArchiveListing baseListing, ArchiveAddedItem item, bool replaces)
    {
        long? size = item.Kind == ArchiveNodeKind.Folder ? null : item.Size;
        return new ArchiveNode(item.Path, item.Kind, size, item.ModifiedUtc, item.Mode, item.LinkTarget, content: null, isHardLink: false)
        {
            Change = replaces || baseListing.Find(item.Path) is not null ? ArchiveChange.Replaced : ArchiveChange.Added,
            DiskPath = item.DiskPath,
        };
    }

    /// <summary>
    /// Adds a node below its folder. A folder above it that is missing is made, as the tree of an archive has it. An entry below a file is not
    /// shown: a removed entry of a file that is replaced has nothing to show.
    /// </summary>
    private static void Attach(ArchiveNode node, Dictionary<string, ArchiveNode> nodes, Dictionary<string, List<ArchiveNode>> children)
    {
        string parent = ArchivePaths.Parent(node.Path);
        if (!EnsureFolder(parent, nodes, children) || nodes.ContainsKey(node.Path))
        {
            return;
        }

        nodes[node.Path] = node;
        children[parent].Add(node);
        if (node.Kind == ArchiveNodeKind.Folder)
        {
            children[node.Path] = [];
        }
    }

    private static bool EnsureFolder(string path, Dictionary<string, ArchiveNode> nodes, Dictionary<string, List<ArchiveNode>> children)
    {
        if (nodes.TryGetValue(path, out ArchiveNode? existing))
        {
            return existing.Kind == ArchiveNodeKind.Folder;
        }

        if (!EnsureFolder(ArchivePaths.Parent(path), nodes, children))
        {
            return false;
        }

        var folder = new ArchiveNode(path, ArchiveNodeKind.Folder, null, null, null, null, null, isHardLink: false);
        nodes[path] = folder;
        children[path] = [];
        children[ArchivePaths.Parent(path)].Add(folder);
        return true;
    }

    private static Stream OpenAddedContent(string path, string disk, CancellationToken cancellation)
    {
        if (!ArchiveAddition.IsRegularFile(disk))
        {
            throw new ArchiveException($"'{ArchivePaths.NameOf(path)}' is gone, or is no longer a regular file, so its content cannot be read.");
        }

        return new ArchiveFile(disk, cancellation);
    }

    private void PushChildren(Stack<ArchiveNode> stack, string folder)
    {
        if (_children.TryGetValue(folder, out List<ArchiveNode>? list))
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                stack.Push(list[i]);
            }
        }
    }
}
