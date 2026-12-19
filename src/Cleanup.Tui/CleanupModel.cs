using Cleanup.Core.Categories;
using Cleanup.Core.Deletion;
using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Tui;

/// <summary>
/// What the tab deletes next: the ticked items in order, their bytes, how many of them cannot be rebuilt, and the titles of those categories.
/// </summary>
public sealed record CleanupDeletePlan(IReadOnlyList<ScanItem> Items, long Bytes, int CannotBeRebuilt, IReadOnlyList<string> CannotBeRebuiltTitles);

/// <summary>
/// The state of the cleanup tab, without any view: the categories and their items from a check, the ticks the user made, the rows the tab
/// shows, and the cursor. It is pure, so a test drives it without a terminal.
/// </summary>
/// <remarks>
/// <para>
/// <b>Ticks.</b> A category has a tick of its own, which starts as its <c>selected</c> setting says and which the user changes. An item
/// follows its category's tick unless the user ticked or unticked it, which the model keeps as an override by path. The category box is on when
/// all its items are ticked, off when none is, and some otherwise. Ticks, overrides, reasons and expanded rows survive a new check.
/// </para>
/// <para>
/// <b>Totals.</b> The ticked count and bytes, the bytes of all items and the ticked bytes per drive are kept up to date with each tick, so a
/// tick of one item costs the same whatever the number of items. Only a change of the rows (an expansion, a new check, a deletion) rebuilds the row
/// list.
/// </para>
/// <para>
/// <b>Order.</b> During a check the categories are in the design's order, as they arrive. A finished check sorts them by size, biggest first, and
/// then by the design's order.
/// </para>
/// </remarks>
public sealed class CleanupModel
{
    private static readonly Dictionary<string, int> DesignIndex = CleanupCategories.All
        .Select((category, index) => (category.Id, index))
        .ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);

    private readonly Func<string, string> _driveOf;
    private readonly List<Category> _categories = [];
    private readonly Dictionary<string, Category> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ItemRef> _items = new(PathComparison.Comparer);
    private readonly Dictionary<string, bool> _categoryTicks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _overrides = new(PathComparison.Comparer);
    private readonly Dictionary<string, string> _reasons = new(PathComparison.Comparer);
    private readonly Dictionary<string, (int Count, long Bytes)> _drives = new(StringComparer.Ordinal);
    private readonly HashSet<CleanupRowKey> _expanded = [];
    private readonly List<CleanupRow> _rows = [];
    private readonly Dictionary<CleanupRowKey, int> _index = [];
    private IReadOnlyList<MissingPath> _missing = [];
    private CleanupRowKey? _cursor;

    // The row the cursor goes back to once a check lists it again, and whether the user has put the cursor anywhere yet: until then it is on the first row.
    private CleanupRowKey? _wanted;
    private bool _placed;
    private DateTime? _checkedAtUtc;
    private int _uncheckedProcesses;
    private long _allBytes;
    private int _tickedCount;
    private long _tickedBytes;

    /// <summary>Creates the model. It has no categories until a check is given to it.</summary>
    /// <param name="driveOf">The drive of a path: the mount that holds it, as a key. Null puts every path on one drive.</param>
    public CleanupModel(Func<string, string>? driveOf = null)
    {
        _driveOf = driveOf ?? (_ => string.Empty);
    }

    /// <summary>The rows the tab shows, top to bottom, the collapsed ones left out.</summary>
    public IReadOnlyList<CleanupRow> Rows => _rows;

    /// <summary>The identity of the cursor's row, or null when there are no rows.</summary>
    public CleanupRowKey? Cursor => _cursor;

    /// <summary>The index of the cursor's row, or -1 when there is none.</summary>
    public int CursorIndex => _cursor is { } key && _index.TryGetValue(key, out int index) ? index : -1;

    /// <summary>When the check ended, in UTC, or null before a check has ended.</summary>
    public DateTime? CheckedAtUtc => _checkedAtUtc;

    /// <summary>The processes of other users whose files could not be looked into.</summary>
    public int UncheckedProcesses => _uncheckedProcesses;

    /// <summary>The number of items in the categories.</summary>
    public int ItemCount => _items.Count;

    /// <summary>The bytes of all the items: what all of them would give back.</summary>
    public long AllBytes => _allBytes;

    /// <summary>The number of ticked items.</summary>
    public int TickedCount => _tickedCount;

    /// <summary>The bytes of the ticked items.</summary>
    public long TickedBytes => _tickedBytes;

    /// <summary>The ticked bytes of each drive, by its key. Only drives with a ticked item are in it.</summary>
    public IReadOnlyDictionary<string, long> TickedBytesByDrive()
    {
        var bytes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach ((string drive, (int count, long total)) in _drives)
        {
            if (count > 0)
            {
                bytes[drive] = total;
            }
        }

        return bytes;
    }

    /// <summary>The categories' ids in the order the design lists them, for the sort of a category that is not in the design: it comes last.</summary>
    public static int DesignOrderOf(string categoryId) => DesignIndex.TryGetValue(categoryId, out int index) ? index : int.MaxValue;

    /// <summary>Clears the categories for a new check. The ticks, the overrides, the expanded rows and the cursor's place are kept.</summary>
    public void BeginCheck()
    {
        _wanted ??= _placed ? _cursor : null;
        _categories.Clear();
        _byId.Clear();
        _items.Clear();
        _drives.Clear();
        _allBytes = 0;
        _tickedCount = 0;
        _tickedBytes = 0;
        _missing = [];
        RebuildRows();
    }

    /// <summary>
    /// Adds a category as it finished during a check, in the design's order. A category whose id is there already is left out, so a repeated
    /// result does not count its items twice.
    /// </summary>
    public void AddCategory(CategoryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_byId.ContainsKey(result.Id))
        {
            return;
        }

        Insert(result);
        RebuildRows();
    }

    /// <summary>
    /// Replaces the categories with those of a finished check, sorted by size, and records the time of the check, the processes that could not be
    /// looked into and the configured paths that do not exist. The overrides and reasons of items that are no longer listed are dropped.
    /// </summary>
    public void SetResult(CleanupScanResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        BeginCheck();
        _checkedAtUtc = result.CheckedAtUtc == default ? null : result.CheckedAtUtc;
        _uncheckedProcesses = result.UncheckedProcesses;
        _missing = result.Missing;
        foreach (CategoryResult category in result.Categories)
        {
            if (!_byId.ContainsKey(category.Id))
            {
                Insert(category);
            }
        }

        _categories.Sort(BySize);
        foreach (string path in _overrides.Keys.Where(path => !_items.ContainsKey(path)).ToList())
        {
            _overrides.Remove(path);
        }

        foreach (string path in _reasons.Keys.Where(path => !_items.ContainsKey(path)).ToList())
        {
            _reasons.Remove(path);
        }

        RebuildRows();
        _wanted = null;
    }

    /// <summary>Forgets the user's ticks, so that every category starts as its own setting says. Used when the configuration changed.</summary>
    public void ResetTicks()
    {
        _categoryTicks.Clear();
        _overrides.Clear();
        foreach (Category category in _categories)
        {
            category.Ticked = category.StartsTicked;
        }

        RecountAll();
        RebuildRows();
    }

    /// <summary>
    /// Removes the items that were deleted: their bytes and ticks leave the totals, and their categories with them when nothing is left. Items
    /// that are not listed are ignored.
    /// </summary>
    public void RemoveItems(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var touched = new HashSet<Category>();
        foreach (string path in paths)
        {
            if (!_items.Remove(path, out ItemRef? item))
            {
                continue;
            }

            Category category = item.Category;
            if (Effective(item))
            {
                ChangeTicked(item, -1);
            }

            category.Bytes -= item.Size;
            _allBytes -= item.Size;
            _overrides.Remove(path);
            _reasons.Remove(path);
            touched.Add(category);
        }

        foreach (Category category in touched)
        {
            category.Items.RemoveAll(item => !_items.ContainsKey(item.Path));
        }

        _categories.RemoveAll(category => touched.Contains(category) && category.Items.Count == 0 && category.Message is null && category.Refused.Count == 0);
        foreach (Category category in touched.Where(category => !_categories.Contains(category)))
        {
            _byId.Remove(category.Id);
        }

        RebuildRows();
    }

    /// <summary>
    /// Records why items were left by a deletion. Each one is unticked and stays in its category, with the reason in its explanation. Items that
    /// are not listed are ignored.
    /// </summary>
    public void SetLeft(IEnumerable<LeftItem> left)
    {
        ArgumentNullException.ThrowIfNull(left);
        foreach (LeftItem leftItem in left)
        {
            string path = leftItem.Item.Path;
            if (!_items.TryGetValue(path, out ItemRef? item))
            {
                continue;
            }

            _reasons[path] = leftItem.Reason;
            if (Effective(item))
            {
                ChangeTicked(item, -1);
            }

            _overrides[path] = false;
        }

        RebuildRows();
    }

    /// <summary>
    /// Forgets the user's ticks of the categories given: the category's own tick and the ticks of its items, so that the category starts as its
    /// setting says. Called before the check that lists the categories again, when their <c>selected</c> setting changed in the configuration.
    /// </summary>
    /// <param name="categoryIds">The ids of the categories.</param>
    public void ForgetTicks(IEnumerable<string> categoryIds)
    {
        ArgumentNullException.ThrowIfNull(categoryIds);
        var ids = categoryIds.ToHashSet(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            _categoryTicks.Remove(id);
        }

        foreach (Category category in _categories.Where(category => ids.Contains(category.Id)))
        {
            category.Ticked = category.StartsTicked;
        }

        foreach (ItemRef item in _items.Values.Where(item => ids.Contains(item.Category.Id)))
        {
            _overrides.Remove(item.Path);
        }

        RecountAll();
        RebuildRows();
    }

    /// <summary>
    /// What the deletion would take: the ticked items in order, their bytes, and the ones that cannot be rebuilt. The items whose paths are in
    /// <paramref name="leftOut"/> are not in it, as the deletion keeps them.
    /// </summary>
    /// <param name="leftOut">The paths of the ticked items to leave out, or null for none.</param>
    public CleanupDeletePlan PlanDelete(ISet<string>? leftOut = null)
    {
        var items = new List<ScanItem>();
        var titles = new List<string>();
        long bytes = 0;
        int cannotBeRebuilt = 0;
        foreach (Category category in _categories)
        {
            int before = items.Count;
            foreach (ScanItem scanItem in category.Items)
            {
                if (!Effective(_items[scanItem.Path]) || leftOut?.Contains(scanItem.Path) == true)
                {
                    continue;
                }

                items.Add(scanItem);
                bytes += scanItem.Size;
                if (!category.Rebuildable)
                {
                    cannotBeRebuilt++;
                }
            }

            if (items.Count > before && !category.Rebuildable)
            {
                titles.Add(category.Title);
            }
        }

        return new CleanupDeletePlan(items, bytes, cannotBeRebuilt, titles);
    }

    /// <summary>The box of a row: the category's, or an item's. The rows that have no box are <see cref="CleanupBox.None"/>.</summary>
    public CleanupBox BoxOf(CleanupRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        switch (row.Key.Kind)
        {
            case CleanupRowKind.Category when _byId.TryGetValue(row.Key.Id, out Category? category):
                return CategoryBox(category);
            case CleanupRowKind.Item when _items.TryGetValue(row.Key.Id, out ItemRef? item):
                return Effective(item) ? CleanupBox.On : CleanupBox.Off;
            default:
                return CleanupBox.None;
        }
    }

    /// <summary>Whether the row at the index can be ticked: a category with items, or an item.</summary>
    public bool CanTick(int index)
    {
        if (index < 0 || index >= _rows.Count)
        {
            return false;
        }

        CleanupRow row = _rows[index];
        return row.Key.Kind switch
        {
            CleanupRowKind.Category => _byId.TryGetValue(row.Key.Id, out Category? category) && category.Items.Count > 0,
            CleanupRowKind.Item => true,
            _ => false,
        };
    }

    /// <summary>Ticks or unticks the row at the index: a category as a whole, an item on its own. Returns false when the row cannot be ticked.</summary>
    public bool TickAt(int index)
    {
        if (!CanTick(index))
        {
            return false;
        }

        CleanupRow row = _rows[index];
        return row.Key.Kind == CleanupRowKind.Category ? ToggleCategory(row.Key.Id) : ToggleItem(row.Key.Id);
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
        foreach (Category category in _categories)
        {
            if (category.Items.Count > 0)
            {
                yield return new CleanupRowKey(CleanupRowKind.Category, category.Id);
            }
        }

        if (_categories.Any(category => category.Refused.Count > 0))
        {
            yield return new CleanupRowKey(CleanupRowKind.Kept, string.Empty);
            foreach (Category category in _categories.Where(category => category.Refused.Count > 0))
            {
                yield return new CleanupRowKey(CleanupRowKind.KeptCategory, category.Id);
            }
        }

        if (_missing.Count > 0)
        {
            yield return new CleanupRowKey(CleanupRowKind.PathsNotFound, string.Empty);
        }
    }

    private bool ToggleCategory(string id)
    {
        Category category = _byId[id];
        bool target = CategoryBox(category) != CleanupBox.On;
        foreach (ScanItem scanItem in category.Items)
        {
            ItemRef item = _items[scanItem.Path];
            bool was = Effective(item);
            _overrides.Remove(scanItem.Path);
            if (was != target)
            {
                ChangeTicked(item, target ? 1 : -1);
            }
        }

        category.Ticked = target;
        _categoryTicks[id] = target;
        return true;
    }

    private bool ToggleItem(string path)
    {
        ItemRef item = _items[path];
        bool now = Effective(item);
        _overrides[path] = !now;
        ChangeTicked(item, now ? -1 : 1);
        return true;
    }

    private bool Effective(ItemRef item) => _overrides.TryGetValue(item.Path, out bool ticked) ? ticked : item.Category.Ticked;

    // Moves an item's bytes into or out of the totals: sign 1 ticks it, -1 unticks it.
    private void ChangeTicked(ItemRef item, int sign)
    {
        long bytes = sign * item.Size;
        item.Category.TickedCount += sign;
        _tickedCount += sign;
        _tickedBytes += bytes;
        (int count, long total) = _drives.GetValueOrDefault(item.Drive);
        _drives[item.Drive] = (count + sign, total + bytes);
    }

    private void RecountAll()
    {
        _tickedCount = 0;
        _tickedBytes = 0;
        _drives.Clear();
        foreach (Category category in _categories)
        {
            category.TickedCount = 0;
        }

        foreach (ItemRef item in _items.Values)
        {
            if (Effective(item))
            {
                ChangeTicked(item, 1);
            }
        }
    }

    private CleanupBox CategoryBox(Category category)
    {
        int count = category.Items.Count;
        if (count == 0)
        {
            return CleanupBox.None;
        }

        if (category.TickedCount == count)
        {
            return CleanupBox.On;
        }

        return category.TickedCount == 0 ? CleanupBox.Off : CleanupBox.Some;
    }

    private bool StartsTicked(string id, bool startsTicked) => _categoryTicks.TryGetValue(id, out bool ticked) ? ticked : startsTicked;

    // Adds a category with its items to the totals, kept in the design's order until a finished check sorts them by size.
    private void Insert(CategoryResult result)
    {
        bool ticked = StartsTicked(result.Id, result.StartsTicked);
        var category = new Category(result, DesignOrderOf(result.Id), ticked);
        _categories.Add(category);
        _byId[result.Id] = category;
        _categories.Sort(ByDesign);

        foreach (ScanItem scanItem in result.Items)
        {
            if (_items.ContainsKey(scanItem.Path))
            {
                continue;
            }

            var item = new ItemRef(category, scanItem, _driveOf(scanItem.Path));
            _items[scanItem.Path] = item;
            category.Items.Add(scanItem);
            category.Bytes += scanItem.Size;
            _allBytes += scanItem.Size;
            if (Effective(item))
            {
                ChangeTicked(item, 1);
            }
        }
    }

    private static int ByDesign(Category a, Category b) => a.Design != b.Design ? a.Design.CompareTo(b.Design) : string.CompareOrdinal(a.Id, b.Id);

    private static int BySize(Category a, Category b) =>
        a.Bytes != b.Bytes ? b.Bytes.CompareTo(a.Bytes) : ByDesign(a, b);

    private void RebuildRows()
    {
        int previous = CursorIndex;
        _rows.Clear();
        _index.Clear();
        foreach (Category category in _categories)
        {
            var key = new CleanupRowKey(CleanupRowKind.Category, category.Id);
            bool expandable = category.Items.Count > 0;
            bool expanded = expandable && _expanded.Contains(key);
            Add(new CleanupRow(
                key,
                0,
                category.Title,
                expandable,
                expanded,
                FolderOf(category.Folders),
                category.Message is null ? category.Bytes : null,
                category.Message is null ? category.Items.Count : null,
                null,
                category.Message,
                !category.Rebuildable,
                category.Id,
                null,
                category.Why,
                category.Cost));
            if (!expanded)
            {
                continue;
            }

            foreach (ScanItem item in category.Items)
            {
                Add(new CleanupRow(
                    new CleanupRowKey(CleanupRowKind.Item, item.Path),
                    1,
                    item.Path,
                    false,
                    false,
                    item.Path,
                    item.Size,
                    null,
                    item.LastUsedUtc,
                    null,
                    !category.Rebuildable,
                    category.Id,
                    _reasons.GetValueOrDefault(item.Path),
                    null));
            }
        }

        AddKept(_categories);
        AddMissing();
        RestoreCursor(previous);
    }

    private void AddKept(IReadOnlyList<Category> categories)
    {
        int refused = categories.Sum(category => category.Refused.Count);
        if (refused == 0)
        {
            return;
        }

        var kept = new CleanupRowKey(CleanupRowKind.Kept, string.Empty);
        bool keptExpanded = _expanded.Contains(kept);
        Add(new CleanupRow(kept, 0, "Kept", true, keptExpanded, null, null, refused, null, null, false, null, null, CleanupTexts.KeptNote(_uncheckedProcesses)));
        if (!keptExpanded)
        {
            return;
        }

        foreach (Category category in categories.Where(category => category.Refused.Count > 0))
        {
            var group = new CleanupRowKey(CleanupRowKind.KeptCategory, category.Id);
            bool expanded = _expanded.Contains(group);
            Add(new CleanupRow(
                group,
                1,
                category.Title,
                true,
                expanded,
                null,
                null,
                category.Refused.Count,
                null,
                null,
                !category.Rebuildable,
                category.Id,
                null,
                CleanupTexts.KeptCategoryNote(category.Refused.Count)));
            if (!expanded)
            {
                continue;
            }

            foreach (RefusedItem item in category.Refused)
            {
                Add(new CleanupRow(
                    new CleanupRowKey(CleanupRowKind.Refused, item.Path),
                    2,
                    item.Path,
                    false,
                    false,
                    item.Path,
                    item.Size,
                    null,
                    null,
                    null,
                    !category.Rebuildable,
                    category.Id,
                    item.Refusal.Text,
                    null));
            }
        }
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

        _cursor = _rows.Count == 0 ? null : _rows[_placed ? Math.Clamp(previous, 0, _rows.Count - 1) : 0].Key;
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

    /// <summary>An item with the category it belongs to and the drive it is on, which its tick counts toward.</summary>
    private sealed class ItemRef(Category category, ScanItem item, string drive)
    {
        public Category Category { get; } = category;
        public ScanItem Item { get; } = item;
        public string Drive { get; } = drive;
        public string Path => Item.Path;
        public long Size => Item.Size;
    }

    /// <summary>A category of the check: its items with the bytes and the ticks the model counts for it.</summary>
    internal sealed class Category
    {
        public Category(CategoryResult result, int design, bool ticked)
        {
            Id = result.Id;
            Title = result.Title;
            Message = result.Message;
            Why = result.Why;
            Cost = result.Cost;
            Rebuildable = result.Rebuildable;
            StartsTicked = result.StartsTicked;
            Folders = result.Folders;
            Refused = result.Refused;
            Design = design;
            Ticked = ticked;
        }

        public string Id { get; }
        public string Title { get; }
        public string? Message { get; }
        public string Why { get; }
        public string Cost { get; }
        public bool Rebuildable { get; }
        public bool StartsTicked { get; }
        public IReadOnlyList<string> Folders { get; }
        public IReadOnlyList<RefusedItem> Refused { get; }
        public int Design { get; }
        public List<ScanItem> Items { get; } = [];
        public bool Ticked { get; set; }
        public int TickedCount { get; set; }
        public long Bytes { get; set; }
    }
}
