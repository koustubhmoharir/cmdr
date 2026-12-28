namespace Shared.Core;

/// <summary>What the planner decided for one entry.</summary>
internal enum PlanAction
{
    /// <summary>The entry is not an item of its own, such as the top-level folder itself, which the layout does not place.</summary>
    Ignored,

    /// <summary>The entry is left out, and its reason is in <see cref="ArchivePlanner.Refusals"/>.</summary>
    Refused,

    /// <summary>The entry is placed, as <see cref="PlanResult.Node"/>, after the folders in <see cref="PlanResult.NewDirectories"/>.</summary>
    Accepted,
}

/// <summary>The planner's decision for one entry. <see cref="Replaced"/> is an earlier entry of the same path that this one supersedes.</summary>
internal readonly record struct PlanResult(
    PlanAction Action,
    PlanNode? Node = null,
    PlanNode? Replaced = null,
    IReadOnlyList<PlanNode>? NewDirectories = null);

/// <summary>
/// Decides what each entry of an archive becomes, in one forward pass, without touching the disk. The scan that counts an archive and the
/// unpacking that writes it run the same planner, so the counts shown are those that are written. It keeps one node per path, and every
/// check is made before a node is changed, so a refused entry leaves no trace.
/// </summary>
/// <remarks>
/// A duplicate path is decided here, as the last entry counts. A file or link replaces an earlier file or link of the same path, and a
/// folder may be entered again. A file where a folder is needed, or the reverse, is refused, and so is a name that differs from an earlier
/// one only in case when the file system ignores case. A parent that is a link is never entered.
/// </remarks>
internal sealed class ArchivePlanner
{
    private readonly ArchiveLayout _layout;
    private readonly string? _newName;
    private readonly string? _top;
    private readonly bool _hasTop;
    private readonly bool _backslash;
    private readonly bool _caseInsensitive;
    private readonly Dictionary<string, PlanNode> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lower = new(StringComparer.Ordinal);
    private readonly List<PlanNode> _all = [];
    private readonly List<ArchiveRefusal> _refusals = [];
    private readonly List<PlanNode> _initial = [];

    /// <summary>
    /// Creates the planner. For a layout other than <see cref="ArchiveLayout.AsIs"/>, <paramref name="topLevel"/> is the single top-level
    /// folder of the archive, or null when there is none. A new folder is created first when the layout is <see cref="ArchiveLayout.NewFolder"/>.
    /// </summary>
    internal ArchivePlanner(ArchiveLayout layout, string? newName, string? topLevel, bool backslashSeparates, bool caseInsensitive)
    {
        _layout = layout;
        _newName = newName;
        _top = layout == ArchiveLayout.AsIs ? null : topLevel;
        _hasTop = _top is not null;
        _backslash = backslashSeparates;
        _caseInsensitive = caseInsensitive;
        if (layout == ArchiveLayout.NewFolder)
        {
            string name = newName ?? throw new ArgumentException("A new folder needs a name.", nameof(newName));
            var root = new PlanNode(name, [name], ArchiveEntryKind.Directory);
            Add(root);
            _initial.Add(root);
        }
    }

    /// <summary>Whether the file system of this system ignores case, so that names differing only in case are the same name.</summary>
    internal static bool DefaultCaseInsensitive => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>The folders that exist before any entry: the new folder of a <see cref="ArchiveLayout.NewFolder"/> extract.</summary>
    internal IReadOnlyList<PlanNode> InitialDirectories => _initial;

    /// <summary>Every entry left out so far, in the order the archive has them.</summary>
    internal IReadOnlyList<ArchiveRefusal> Refusals => _refusals;

    /// <summary>The nodes that are placed now, parents before their children, since a folder is always planned before what is in it.</summary>
    internal IEnumerable<PlanNode> Placed => _all.Where(node => node.Alive);

    /// <summary>The planner for the scan. Nothing is laid out: the archive's own structure is used.</summary>
    internal static ArchivePlanner ForScan(ArchiveFormat format, bool caseInsensitive) =>
        new(ArchiveLayout.AsIs, null, null, format.BackslashSeparates(), caseInsensitive);

    /// <summary>Decides one entry, and records it as placed or refused.</summary>
    internal PlanResult Plan(ArchiveEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Unusable is not null)
        {
            return Refuse(entry, entry.Unusable);
        }

        if (entry.Kind == ArchiveEntryKind.Other)
        {
            return Refuse(entry, entry.OtherReason ?? "is not a file, a folder or a link");
        }

        ArchivePath.Parsed name = ArchivePath.Parse(entry.RawName, _backslash);
        if (name.Refusal is not null)
        {
            return Refuse(entry, name.Refusal);
        }

        if (name.Parts.Count == 0)
        {
            return entry.Kind == ArchiveEntryKind.Directory ? new PlanResult(PlanAction.Ignored) : Refuse(entry, "has no name");
        }

        if (!TryMap(name.Parts, out string[] mapped, out string? outside))
        {
            return Refuse(entry, outside!);
        }

        if (mapped.Length == 0)
        {
            return entry.Kind == ArchiveEntryKind.Directory ? new PlanResult(PlanAction.Ignored) : Refuse(entry, "is a file where the top-level folder is needed");
        }

        // Every folder above the entry must be a folder of the archive, or be made here. A link is never entered.
        var missing = new List<string[]>();
        for (int i = 1; i < mapped.Length; i++)
        {
            string[] prefix = mapped[..i];
            PlanNode? found = Find(Key(prefix), out string? clash);
            if (clash is not null)
            {
                return Refuse(entry, Clash(Key(prefix), clash));
            }

            if (found is null)
            {
                missing.Add(prefix);
            }
            else if (found.Kind != ArchiveEntryKind.Directory)
            {
                return Refuse(entry, found.Kind == ArchiveEntryKind.SymbolicLink
                    ? $"would be written through the link '{found.Key}'"
                    : $"would be placed inside '{found.Key}', which is a file in the archive");
            }
        }

        PlanNode? existing = Find(Key(mapped), out string? ownClash);
        if (ownClash is not null)
        {
            return Refuse(entry, Clash(Key(mapped), ownClash));
        }

        if (existing is not null)
        {
            if (existing.Kind == ArchiveEntryKind.Directory && entry.Kind != ArchiveEntryKind.Directory)
            {
                return Refuse(entry, $"would replace the folder '{existing.Key}' in the archive");
            }

            if (existing.Kind != ArchiveEntryKind.Directory && entry.Kind == ArchiveEntryKind.Directory)
            {
                return Refuse(entry, $"would replace the file '{existing.Key}' in the archive with a folder");
            }
        }

        long size = entry.Size;
        string? linkTarget = null;
        PlanNode? source = null;
        if (entry.Kind == ArchiveEntryKind.SymbolicLink)
        {
            if (entry.LinkName is null)
            {
                return Refuse(entry, "has no target");
            }

            // The depth counts the folders between the top of the extracted tree and the link's own folder.
            int depth = name.Parts.Count - 1 - (_hasTop ? 1 : 0);
            string? problem = ArchivePath.LinkTargetProblem(entry.LinkName, _backslash || OperatingSystem.IsWindows(), depth);
            if (problem is not null)
            {
                return Refuse(entry, problem);
            }

            linkTarget = entry.LinkName;
        }
        else if (entry.Kind == ArchiveEntryKind.HardLink)
        {
            string notAFile = $"links to '{entry.LinkName}', which is not a file in the archive before it";
            if (entry.LinkName is null)
            {
                return Refuse(entry, "has no file to link to");
            }

            ArchivePath.Parsed target = ArchivePath.Parse(entry.LinkName, _backslash);
            if (target.Refusal is not null || target.Parts.Count == 0 || !TryMap(target.Parts, out string[] targetMapped, out _))
            {
                return Refuse(entry, notAFile);
            }

            PlanNode? file = Find(Key(targetMapped), out string? targetClash);
            if (file is null || targetClash is not null || file.Kind != ArchiveEntryKind.File)
            {
                return Refuse(entry, notAFile);
            }

            if (file.Key == Key(mapped))
            {
                return Refuse(entry, "links to itself");
            }

            source = file;
            size = file.Size;
        }

        // Nothing has been changed so far. Now the entry is placed.
        var created = new List<PlanNode>();
        foreach (string[] prefix in missing)
        {
            var folder = new PlanNode(Key(prefix), prefix, ArchiveEntryKind.Directory);
            Add(folder);
            created.Add(folder);
        }

        PlanNode? replaced = null;
        PlanNode node;
        if (existing is { Kind: ArchiveEntryKind.Directory } && entry.Kind == ArchiveEntryKind.Directory)
        {
            node = existing;
        }
        else
        {
            if (existing is not null)
            {
                existing.Alive = false;
                replaced = existing;
            }

            node = new PlanNode(entry.RawName, mapped, entry.Kind) { Size = size, LinkTarget = linkTarget, Source = source };
            Add(node);
        }

        node.Mode = entry.Mode;

        // Windows cannot store a time before 1601, and such a time in an archive is not a real one.
        node.ModifiedUtc = entry.ModifiedUtc is { Year: > 1601 } ? entry.ModifiedUtc : null;
        return new PlanResult(PlanAction.Accepted, node, replaced, created);
    }

    /// <summary>
    /// What the archive holds, as the planner has placed it: the top-level folder when there is one, the number of items that land
    /// directly in the folder holding them, the files, the bytes, and the refused entries.
    /// </summary>
    internal ArchiveContents Summarize(ArchiveFormat format)
    {
        List<PlanNode> alive = _all.Where(node => node.Alive).ToList();
        string? top = TopLevelOf(alive);
        int depth = top is null ? 1 : 2;
        int direct = alive.Count(node => node.Parts.Length == depth);
        int files = alive.Count(node => node.Kind == ArchiveEntryKind.File);
        long total = 0;
        foreach (PlanNode node in alive.Where(node => node.Kind is ArchiveEntryKind.File or ArchiveEntryKind.HardLink))
        {
            // The sizes are only what the archive claims, so their sum may be more than a number holds.
            total = node.Size > long.MaxValue - total ? long.MaxValue : total + node.Size;
        }

        int items = alive.Count(node => node.Kind is ArchiveEntryKind.File or ArchiveEntryKind.SymbolicLink or ArchiveEntryKind.HardLink);
        return new ArchiveContents(format, top, direct, files, total, _refusals.ToArray()) { ItemCount = items };
    }

    /// <summary>The single top-level folder of the placed entries, or null when there is none, as for an archive of one file.</summary>
    private static string? TopLevelOf(IReadOnlyList<PlanNode> alive)
    {
        if (alive.Count == 0)
        {
            return null;
        }

        string first = alive[0].Parts[0];
        foreach (PlanNode node in alive)
        {
            if (node.Parts[0] != first || (node.Parts.Length == 1 && node.Kind != ArchiveEntryKind.Directory))
            {
                return null;
            }
        }

        return first;
    }

    /// <summary>
    /// The parts of an archive path in the layout. With a top-level folder, the folder is dropped (<see cref="ArchiveLayout.Contents"/>) or
    /// replaced by the new folder (<see cref="ArchiveLayout.NewFolder"/>). An entry outside the top-level folder cannot be placed.
    /// </summary>
    private bool TryMap(IReadOnlyList<string> parts, out string[] mapped, out string? reason)
    {
        reason = null;
        IEnumerable<string> rest = parts;
        if (_hasTop)
        {
            if (parts.Count == 0 || parts[0] != _top)
            {
                mapped = [];
                reason = $"is outside the top-level folder '{_top}'";
                return false;
            }

            rest = parts.Skip(1);
        }

        mapped = _layout == ArchiveLayout.NewFolder ? [_newName!, .. rest] : rest.ToArray();
        return true;
    }

    /// <summary>
    /// The node at a key, or null. With a case-insensitive file system, a key that differs only in case from a node is reported as a clash
    /// through <paramref name="clash"/>, which holds the key of that node.
    /// </summary>
    private PlanNode? Find(string key, out string? clash)
    {
        clash = null;
        if (_nodes.TryGetValue(key, out PlanNode? node))
        {
            return node;
        }

        if (_caseInsensitive && _lower.TryGetValue(key.ToLowerInvariant(), out string? other))
        {
            clash = other;
            return _nodes[other];
        }

        return null;
    }

    private void Add(PlanNode node)
    {
        _nodes[node.Key] = node;
        if (_caseInsensitive)
        {
            _lower[node.Key.ToLowerInvariant()] = node.Key;
        }

        _all.Add(node);
    }

    private PlanResult Refuse(ArchiveEntry entry, string reason)
    {
        _refusals.Add(new ArchiveRefusal(entry.RawName, reason));
        return new PlanResult(PlanAction.Refused);
    }

    private static string Clash(string key, string other) => $"differs only in case from '{other}', which is already in the archive";

    private static string Key(IReadOnlyList<string> parts) => string.Join('/', parts);
}
