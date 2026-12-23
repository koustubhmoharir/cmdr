using Cleanup.Core.Categories;
using Cleanup.Core.Deletion;
using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Tui;

/// <summary>
/// What the tab deletes next: the ticked items in order, their bytes, how many of them cannot be rebuilt, and the titles of those categories.
/// </summary>
public sealed record CleanupDeletePlan(IReadOnlyList<ScanItem> Items, long Bytes, int CannotBeRebuilt, IReadOnlyList<string> CannotBeRebuiltTitles)
{
    public IReadOnlyList<RefusedItem> UnsafeItems { get; init; } = [];
}

/// <summary>Cached category trees, a projection of the expanded rows, and selection totals.</summary>
public sealed class CleanupModel
{
    private static readonly Dictionary<string, int> DesignIndex = CleanupCategories.All
        .Select((category, index) => (category.Id, index))
        .ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);

    private static readonly CleanupRowKey Safe = new(CleanupRowKind.Safe, "");
    private static readonly CleanupRowKey Unsafe = new(CleanupRowKind.Kept, "");
    private readonly Func<string, string> _driveOf;
    private readonly Dictionary<string, CategoryResult> _results = new();
    private readonly Dictionary<CleanupRowKey, Node> _nodes = [];
    private readonly Dictionary<string, Node> _leaves = new(PathComparison.Comparer);
    private readonly Dictionary<string, bool> _categoryTicks = new();
    private readonly Dictionary<string, bool> _overrides = new(PathComparison.Comparer);
    private readonly Dictionary<string, string> _reasons = new(PathComparison.Comparer);
    private readonly Dictionary<string, (int Count, long Bytes)> _drives = new();
    private readonly HashSet<CleanupRowKey> _expanded = [Safe, Unsafe];
    private readonly HashSet<CleanupRowKey> _collapsedFolders = [];
    private readonly List<CleanupRow> _rows = [];
    private readonly Dictionary<CleanupRowKey, int> _index = [];
    private IReadOnlyList<MissingPath> _missing = [];
    private CleanupRowKey? _cursor, _wanted;
    private bool _placed, _checking;

    public CleanupModel(Func<string, string>? driveOf = null) => _driveOf = driveOf ?? (_ => string.Empty);
    public IReadOnlyList<CleanupRow> Rows => _rows;
    public CleanupRowKey? Cursor => _cursor;
    public int CursorIndex => _cursor is { } key && _index.TryGetValue(key, out int index) ? index : -1;
    public DateTime? CheckedAtUtc { get; private set; }
    public int UncheckedProcesses { get; private set; }
    public int ItemCount { get; private set; }
    public long AllBytes { get; private set; }
    public int TickedCount { get; private set; }
    public long TickedBytes { get; private set; }
    public int UnsafeTickedCount { get; private set; }
    public long UnsafeTickedBytes { get; private set; }

    public IReadOnlyDictionary<string, long> TickedBytesByDrive() =>
        _drives.Where(pair => pair.Value.Count > 0).ToDictionary(pair => pair.Key, pair => pair.Value.Bytes);

    public static int DesignOrderOf(string categoryId) => DesignIndex.GetValueOrDefault(categoryId, int.MaxValue);

    // Only leaves have deletion targets. Directory nodes are display groups even
    // when every leaf below one is selected. A tick updates just its ancestor chain.
    private sealed class Node(CleanupRow row, Node? parent = null)
    {
        public CleanupRow Row = row;
        public readonly Node? Parent = parent;
        public readonly List<Node> Children = [];
        public ScanItem? Target;
        public RefusedItem? Refusal;
        public string Drive = "";
        public readonly bool Unsafe = parent?.Unsafe ?? row.Key.Kind == CleanupRowKind.KeptCategory;
        public int Eligible, Selected;

        public void Aggregate()
        {
            Children.Sort(BySize);
            Eligible = Children.Sum(n => n.Eligible);
            int measured = Children.Count(n => n.Row.Size.HasValue);
            Row = Row with
            {
                Size = measured > 0 ? Children.Sum(n => n.Row.Size ?? 0) : null,
                PartialSize = measured < Children.Count || Children.Any(n => n.Row.PartialSize),
                Count = Children.Sum(n => n.Row.Count ?? 1),
                Expandable = Children.Count != 0,
            };
        }
    }

    private static int BySize(Node a, Node b)
    {
        int order = Nullable.Compare(b.Row.Size, a.Row.Size);
        return order != 0 ? order : string.CompareOrdinal(a.Row.Title, b.Row.Title);
    }

    internal sealed record VisualState(int Version, CleanupRowKey? Cursor, CleanupRowKey[]? Expanded, CleanupRowKey[]? CollapsedFolders, int Scroll);

    internal VisualState CaptureVisualState(int scroll) => new(1, _wanted ?? _cursor,
        _expanded.Where(k => k.Kind != CleanupRowKind.Directory).ToArray(), _collapsedFolders.ToArray(), scroll);

    internal bool RestoreVisualState(VisualState state)
    {
        if (state.Version != 1 || state.Expanded is null || state.CollapsedFolders is null ||
            state.Expanded.Any(k => k.Id is null || !Enum.IsDefined(k.Kind)) ||
            state.CollapsedFolders.Any(k => k.Id is null || k.Kind != CleanupRowKind.Directory) ||
            (state.Cursor is { } c && (c.Id is null || !Enum.IsDefined(c.Kind)))) return false;
        _expanded.Clear();
        _expanded.UnionWith(state.Expanded.Where(k => k.Kind is CleanupRowKind.Safe or CleanupRowKind.Kept or CleanupRowKind.Category or CleanupRowKind.KeptCategory or CleanupRowKind.PathsNotFound));
        _collapsedFolders.Clear();
        _collapsedFolders.UnionWith(state.CollapsedFolders);
        _wanted = state.Cursor;
        RebuildRows();
        return true;
    }

    internal bool IsChecking => _checking;

    internal void CancelPendingVisualCursor() => _wanted = null;

    public void BeginCheck()
    {
        _wanted ??= _placed ? _cursor : null;
        _checking = true;
        _results.Clear();
        _nodes.Clear();
        _expanded.RemoveWhere(k => k.Kind == CleanupRowKind.Directory);
        _leaves.Clear();
        _drives.Clear();
        AllBytes = TickedBytes = UnsafeTickedBytes = 0;
        ItemCount = TickedCount = UnsafeTickedCount = UncheckedProcesses = 0;
        CheckedAtUtc = null;
        _missing = [];
        RebuildRows();
    }

    public void SetPending(IReadOnlyList<(string Id, string Title)> categories)
    {
        foreach (var (id, title) in categories)
        {
            var key = new CleanupRowKey(CleanupRowKind.Category, id);
            _nodes[key] = new Node(new CleanupRow(key, 1, title, false, false, null, null, null, null, null,
                false, id, null, null, Progress: "Waiting…"));
        }
        RebuildRows();
    }

    public void SetProgress(string id, long seen)
    {
        var key = new CleanupRowKey(CleanupRowKind.Category, id);
        if (!_nodes.TryGetValue(key, out Node? node) || node.Row.Progress is null) return;
        string status = seen == 0 ? "Checking…" : $"Checking… {CleanupTexts.Count(seen)}";
        node.Row = node.Row with { Progress = status };
        if (_index.TryGetValue(key, out int index)) _rows[index] = node.Row;
    }

    public void AddCategory(CategoryResult result)
    {
        if (!_results.TryAdd(result.Id, result)) return;
        Insert(result);
        RebuildRows();
    }

    public void SetResult(CleanupScanResult result)
    {
        BeginCheck();
        _checking = false;
        CheckedAtUtc = result.CheckedAtUtc == default ? null : result.CheckedAtUtc;
        UncheckedProcesses = result.UncheckedProcesses;
        _missing = result.Missing;
        foreach (var category in result.Categories)
            if (_results.TryAdd(category.Id, category)) Insert(category);
        foreach (var path in _overrides.Keys.Where(p => !_leaves.TryGetValue(p, out var leaf) || leaf.Refusal != null).ToList())
            _overrides.Remove(path);
        foreach (var path in _reasons.Keys.Where(p => !_leaves.ContainsKey(p)).ToList()) _reasons.Remove(path);
        RebuildRows();
        _wanted = null;
    }

    private void Insert(CategoryResult category)
    {
        Build(category, false, category.Items.Select(i => new Entry(i.Path, i.Size, i.LastUsedUtc, i, null)));
        if (category.Refused.Count > 0)
            Build(category, true, category.Refused.Select(i => new Entry(i.Path, i.Size, i.LastUsedUtc, i.OverrideItem, i)));
    }

    private sealed record Entry(string Path, long? Size, DateTime? Used, ScanItem? Target, RefusedItem? Refusal);

    private void Build(CategoryResult category, bool refused, IEnumerable<Entry> entries)
    {
        string id = category.Id;
        var key = new CleanupRowKey(refused ? CleanupRowKind.KeptCategory : CleanupRowKind.Category, id);
        var root = new Node(new CleanupRow(key, 1, category.Title, false, false, FolderOf(category.Folders),
            category.Message == null ? 0 : null, category.Message == null ? 0 : null, null, category.Message,
            !category.Rebuildable, id, refused ? CleanupTexts.CategoryWarning(category.Refused) : null,
            refused ? CleanupTexts.KeptCategoryNote(category.Refused.Count) : category.Why,
            refused ? null : category.Cost));
        _nodes[key] = root;
        var ordered = entries.Where(e => !_leaves.ContainsKey(e.Path)).DistinctBy(e => e.Path, PathComparison.Comparer)
            .OrderBy(e => e.Path, PathComparison.Comparer);
        var paths = ordered.Select(e => new PathItem<Entry>(e, Steps(e.Path), 0, false));
        Populate(root, PathRuns.Build(paths));
        if (!refused)
        {
            AllBytes += root.Row.Size ?? 0;
            ItemCount += root.Row.Count ?? 0;
        }

        void Populate(Node parent, IReadOnlyList<PathRunEntry<Entry>> children)
        {
            int depth = parent.Row.Depth + 1;
            foreach (var child in children)
            {
                Node node;
                if (child is PathRunGroup<Entry> group)
                {
                    var folderKey = new CleanupRowKey(CleanupRowKind.Directory, $"{key.Kind}:{id}:{group.Ordinal}:{group.FullPath}");
                    node = new Node(new CleanupRow(folderKey, depth, group.Name, true, true, group.FullPath, null, null,
                        null, null, false, id, null, group.FullPath), parent);
                    Populate(node, group.Entries);
                    if (!_collapsedFolders.Contains(folderKey)) _expanded.Add(folderKey);
                }
                else
                {
                    var file = (PathRunItem<Entry>)child;
                    Entry entry = file.Value;
                    var itemKey = new CleanupRowKey(refused ? CleanupRowKind.Refused : CleanupRowKind.Item, entry.Path);
                    string name = parent == root ? entry.Path : file.Directory + Path.GetFileName(entry.Path);
                    node = new Node(new CleanupRow(itemKey, depth, name, false, false, entry.Path, entry.Size, null, entry.Used,
                        null, !category.Rebuildable, id, _reasons.GetValueOrDefault(entry.Path) ?? entry.Refusal?.Refusal.Text, null), parent)
                    {
                        Target = entry.Target, Refusal = entry.Refusal, Eligible = entry.Target == null ? 0 : 1,
                    };
                    _leaves.Add(entry.Path, node);
                    if (entry.Target != null)
                    {
                        node.Drive = _driveOf(entry.Path);
                        if (!refused && _overrides.GetValueOrDefault(entry.Path, _categoryTicks.GetValueOrDefault(id, category.StartsTicked)))
                            SetTick(node, true);
                    }
                }
                parent.Children.Add(node);
                _nodes.Add(node.Row.Key, node);
            }
            if (parent.Children.Count > 0) parent.Aggregate();
        }
    }

    private static List<PathStep> Steps(string path)
    {
        var steps = new List<PathStep>();
        for (string? dir = Path.GetDirectoryName(path); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null) break;
            steps.Add(new PathStep(Path.EndsInDirectorySeparator(parent) ? dir : Path.GetFileName(dir), dir));
        }
        steps.Reverse();
        return steps;
    }

    public void ResetTicks() => ForgetTicks(_results.Keys);
    public void ForgetTicks(IEnumerable<string> categoryIds)
    {
        var ids = categoryIds.ToHashSet();
        foreach (string id in ids) _categoryTicks.Remove(id);
        foreach (Node leaf in _leaves.Values.Where(n => ids.Contains(n.Row.CategoryId!)))
        {
            _overrides.Remove(leaf.Row.Key.Id);
            SetTick(leaf, leaf.Refusal == null && _results[leaf.Row.CategoryId!].StartsTicked);
        }
    }

    public void RemoveItems(IEnumerable<string> paths)
    {
        var removed = paths.ToHashSet(PathComparison.Comparer);
        if (!removed.Overlaps(_leaves.Keys)) return;
        var remaining = _results.Values.Select(c => c with
        {
            Items = c.Items.Where(i => !removed.Contains(i.Path)).ToArray(),
            Refused = c.Refused.Where(i => !removed.Contains(i.Path)).ToArray(),
        }).Where(c => c.Items.Count + c.Refused.Count > 0 || c.Message != null ||
            _results[c.Id].Items.Count + _results[c.Id].Refused.Count == 0).ToArray();
        SetResult(new CleanupScanResult(null, remaining, UncheckedProcesses, CheckedAtUtc ?? default, _missing));
    }

    public void SetLeft(IEnumerable<LeftItem> left)
    {
        foreach (var entry in left)
        {
            string path = entry.Item.Path;
            if (!_leaves.TryGetValue(path, out Node? node)) continue;
            _reasons[path] = entry.Reason;
            node.Row = node.Row with { Reason = entry.Reason };
            if (node.Refusal == null) _overrides[path] = false;
            SetTick(node, false);
        }
        RebuildRows();
    }

    public CleanupDeletePlan PlanDelete(ISet<string>? leftOut = null)
    {
        var items = new List<ScanItem>();
        var warnings = new List<RefusedItem>();
        var titles = new List<string>();
        int irreversible = 0;
        long bytes = 0;
        foreach (var category in Categories(false).Concat(Categories(true)))
        {
            foreach (Node leaf in Leaves(category))
            {
                if (leaf.Selected == 0 || leaf.Target is not { } item || leftOut?.Contains(item.Path) == true) continue;
                items.Add(item);
                bytes += item.Size;
                if (leaf.Refusal != null) warnings.Add(leaf.Refusal);
                if (!category.Row.CannotBeRebuilt) continue;
                irreversible++;
                if (!titles.Contains(category.Row.Title)) titles.Add(category.Row.Title);
            }
        }
        return new CleanupDeletePlan(items, bytes, irreversible, titles) { UnsafeItems = warnings };
    }

    private static IEnumerable<Node> Leaves(Node node)
    {
        if (node.Target != null) yield return node;
        foreach (var child in node.Children)
            foreach (var leaf in Leaves(child)) yield return leaf;
    }

    public CleanupBox BoxOf(CleanupRow row)
    {
        if (!_nodes.TryGetValue(row.Key, out var node) || node.Eligible == 0 || (_checking && node.Unsafe)) return CleanupBox.None;
        return node.Selected == 0 ? CleanupBox.Off : node.Selected == node.Eligible ? CleanupBox.On : CleanupBox.Some;
    }

    public bool CanTick(int index) => index >= 0 && index < _rows.Count && BoxOf(_rows[index]) != CleanupBox.None;

    public bool TickAt(int index)
    {
        if (!CanTick(index)) return false;
        var node = _nodes[_rows[index].Key];
        bool target = node.Selected != node.Eligible;
        bool whole = node.Row.Key.Kind == CleanupRowKind.Category;
        if (whole) _categoryTicks[node.Row.Key.Id] = target;
        foreach (var leaf in Leaves(node))
        {
            if (whole) _overrides.Remove(leaf.Row.Key.Id);
            else if (leaf.Refusal == null) _overrides[leaf.Row.Key.Id] = target;
            SetTick(leaf, target);
        }
        return true;
    }

    private void SetTick(Node leaf, bool ticked)
    {
        if (leaf.Target == null || ticked == (leaf.Selected != 0)) return;
        int sign = ticked ? 1 : -1;
        long bytes = sign * leaf.Target.Size;
        for (Node? node = leaf; node != null; node = node.Parent) node.Selected += sign;
        TickedCount += sign;
        TickedBytes += bytes;
        if (leaf.Refusal != null)
        {
            UnsafeTickedCount += sign;
            UnsafeTickedBytes += bytes;
        }
        var (count, total) = _drives.GetValueOrDefault(leaf.Drive);
        _drives[leaf.Drive] = (count + sign, total + bytes);
    }

    /// <summary>Moves the cursor by a number of rows, stopping at the first and the last row.</summary>
    public void MoveCursor(int delta) => CursorTo(Math.Max(0, CursorIndex) + delta);

    /// <summary>Puts the cursor on the row at the index, clamped to the rows. With no rows there is no cursor.</summary>
    public void CursorTo(int index)
    {
        if (_rows.Count == 0)
        {
            _cursor = null;
            return;
        }

        _cursor = _rows[Math.Clamp(index, 0, _rows.Count - 1)].Key;
        _placed = true;
        _wanted = null;
    }

    /// <summary>The index of the row above the row at the index, that is its parent, or -1 for a top row.</summary>
    public int ParentIndex(int index)
    {
        if (index <= 0 || index >= _rows.Count)
        {
            return -1;
        }

        int depth = _rows[index].Depth;
        for (int i = index - 1; i >= 0; i--)
        {
            if (_rows[i].Depth < depth)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Right: expands a collapsed row. An expanded row, or one with nothing below it, goes to its first row below it, when it has one.
    /// </summary>
    public void Right(int index)
    {
        if (index < 0 || index >= _rows.Count)
        {
            return;
        }

        CleanupRow row = _rows[index];
        if (row.Expandable && !row.Expanded)
        {
            Expand(index);
        }
        else if (index + 1 < _rows.Count && _rows[index + 1].Depth > row.Depth)
        {
            CursorTo(index + 1);
        }
    }

    /// <summary>Left: collapses an expanded row. Otherwise the cursor goes to the row above it that holds it.</summary>
    public void Left(int index)
    {
        if (index < 0 || index >= _rows.Count)
        {
            return;
        }

        CleanupRow row = _rows[index];
        if (row.Expandable && row.Expanded)
        {
            Collapse(index);
        }
        else
        {
            int parent = ParentIndex(index);
            if (parent >= 0)
            {
                CursorTo(parent);
            }
        }
    }

    /// <summary>Expands the row at the index, when it has rows below it.</summary>
    public void Expand(int index)
    {
        if (index < 0 || index >= _rows.Count || !_rows[index].Expandable)
        {
            return;
        }

        _collapsedFolders.Remove(_rows[index].Key);
        _expanded.Add(_rows[index].Key);
        RebuildRows();
    }

    /// <summary>
    /// Collapses the row at the index. A cursor that was below it moves onto it, as its rows are not shown any more.
    /// </summary>
    public void Collapse(int index)
    {
        if (index < 0 || index >= _rows.Count || !_rows[index].Expandable)
        {
            return;
        }

        CleanupRow row = _rows[index];
        int cursor = CursorIndex;
        if (cursor > index && cursor < SubtreeEnd(index))
        {
            _cursor = row.Key;
        }

        if (row.Key.Kind == CleanupRowKind.Directory) _collapsedFolders.Add(row.Key);
        _expanded.Remove(row.Key);
        RebuildRows();
    }

    /// <summary>Whether any row that has rows below it is collapsed. Alt+0 expands all when this is true, and collapses all otherwise.</summary>
    public bool IsAnyCollapsed => ExpandableKeys().Any(key => !_expanded.Contains(key));

    /// <summary>Whether any row has rows below it at all.</summary>
    public bool CanExpandAll => ExpandableKeys().Any();

    /// <summary>Expands every row that has rows below it.</summary>
    public void ExpandAll()
    {
        _collapsedFolders.Clear();
        foreach (CleanupRowKey key in ExpandableKeys())
        {
            _expanded.Add(key);
        }

        RebuildRows();
    }

    /// <summary>Collapses every row. The cursor moves to the top row that holds it.</summary>
    public void CollapseAll()
    {
        int cursor = CursorIndex;
        if (cursor >= 0)
        {
            while (_rows[cursor].Depth > 0 && ParentIndex(cursor) >= 0)
            {
                cursor = ParentIndex(cursor);
            }

            _cursor = _rows[cursor].Key;
        }

        _collapsedFolders.UnionWith(_expanded.Where(k => k.Kind == CleanupRowKind.Directory));
        _expanded.Clear();
        RebuildRows();
    }

    // The rows below the row at the index end before the first row that is not deeper than it.
    private int SubtreeEnd(int index)
    {
        int depth = _rows[index].Depth;
        int end = index + 1;
        while (end < _rows.Count && _rows[end].Depth > depth)
        {
            end++;
        }

        return end;
    }

    private IEnumerable<CleanupRowKey> ExpandableKeys()
    {
        if (_nodes.Count > 0) yield return Safe;
        if (_results.Values.Any(c => c.Refused.Count > 0)) yield return Unsafe;
        foreach (var node in _nodes.Values)
            if (node.Row.Expandable) yield return node.Row.Key;
        if (_missing.Count > 0) yield return new(CleanupRowKind.PathsNotFound, "");
    }

    private IEnumerable<Node> Categories(bool refused)
    {
        var kind = refused ? CleanupRowKind.KeptCategory : CleanupRowKind.Category;
        return _nodes.Values.Where(n => n.Row.Key.Kind == kind)
            .OrderByDescending(n => _checking ? 0 : n.Row.Size)
            .ThenBy(n => DesignOrderOf(n.Row.Key.Id)).ThenBy(n => n.Row.Key.Id, StringComparer.Ordinal);
    }

    private void RebuildRows()
    {
        int previous = CursorIndex;
        _rows.Clear();
        _index.Clear();
        AddSection(Safe, "Safe to delete", Categories(false).ToList(), "Items that passed the cleanup checks.");
        AddSection(Unsafe, "Not safe to delete", Categories(true).ToList(), CleanupTexts.KeptNote(UncheckedProcesses));
        AddMissing();
        RestoreCursor(previous);
    }

    private void AddSection(CleanupRowKey key, string title, List<Node> categories, string note)
    {
        if (categories.Count == 0) return;
        var measured = categories.Where(c => c.Row.Size.HasValue).ToList();
        bool expanded = _expanded.Contains(key);
        Add(new CleanupRow(key, 0, title, true, expanded, null,
            measured.Count == 0 ? null : measured.Sum(c => c.Row.Size), categories.Sum(c => c.Row.Count), null,
            null, false, null, null, note, PartialSize: categories.Any(c => c.Row.PartialSize || c.Row.Progress != null)));
        if (expanded) foreach (var category in categories) ShowNode(category);
    }

    private void ShowNode(Node node)
    {
        bool expanded = node.Row.Expandable && _expanded.Contains(node.Row.Key);
        Add(node.Row.Expanded == expanded ? node.Row : node.Row with { Expanded = expanded });
        if (expanded) foreach (var child in node.Children) ShowNode(child);
    }

    private void AddMissing()
    {
        if (_missing.Count == 0)
        {
            return;
        }

        var root = new CleanupRowKey(CleanupRowKind.PathsNotFound, string.Empty);
        bool expanded = _expanded.Contains(root);
        Add(new CleanupRow(root, 0, "Paths not found", true, expanded, null, null, _missing.Count, null, null, false, null, null, CleanupTexts.PathsNotFoundNote));
        if (!expanded)
        {
            return;
        }

        foreach (MissingPath missing in _missing)
        {
            Add(new CleanupRow(
                new CleanupRowKey(CleanupRowKind.MissingPath, missing.Member + "\n" + missing.Path),
                1,
                missing.Path,
                false,
                false,
                missing.Path,
                null,
                null,
                null,
                null,
                false,
                null,
                null,
                CleanupTexts.MissingNote(missing.Member)));
        }
    }

    private void Add(CleanupRow row)
    {
        _index.TryAdd(row.Key, _rows.Count);
        _rows.Add(row);
    }

    private void RestoreCursor(int previous)
    {
        if (_wanted is { } wanted && _index.ContainsKey(wanted))
        {
            _cursor = wanted;
            return;
        }

        if (_placed && _cursor is { } key && _index.ContainsKey(key))
        {
            return;
        }

        _cursor = _rows.Count == 0 ? null : _rows[_placed ? Math.Clamp(previous, 0, _rows.Count - 1) : Math.Max(0, _rows.FindIndex(r => r.Key.Kind == CleanupRowKind.Category))].Key;
    }

    // The folder that Enter shows for a category: its first folder, cut at the first pattern.
    private static string? FolderOf(IReadOnlyList<string> folders)
    {
        if (folders.Count == 0)
        {
            return null;
        }

        string folder = folders[0];
        int star = folder.IndexOf('*');
        if (star >= 0)
        {
            folder = folder[..star];
            int slash = folder.LastIndexOfAny(['/', '\\']);
            folder = slash > 0 ? folder[..slash] : folder;
        }

        return folder.Length == 0 ? null : folder;
    }

}
