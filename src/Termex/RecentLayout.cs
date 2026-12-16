using Shared.Tui;

namespace Termex;

/// <summary>The kinds of row of the Recent files tree (see <see cref="RecentLayout"/>).</summary>
internal enum RecentRowKind
{
    /// <summary>The header of a group: its name, with the group's files and folders under it.</summary>
    Header,

    /// <summary>A folder node: its name, with its own files and its child folders under it.</summary>
    Node,

    /// <summary>A grid row of the files a node holds: one to as many files as fit the width, each in its column.</summary>
    Files,
}

/// <summary>A file in a grid row: the file, the column its cell starts at, and the column its text starts at.</summary>
/// <param name="File">The file.</param>
/// <param name="Column">The column the cell starts at, counted from the left of the list. A pinned file's marker is drawn here.</param>
/// <param name="Text">The column the file's directory and name start at: the cell's column, plus the marker room when the node has a pinned file.</param>
internal sealed record RecentCell(RecentFileItem File, int Column, int Text);

/// <summary>
/// A row of the Recent files tree. A header or node row holds the node and whether it is expanded; a grid row holds the files of its node's grid
/// in cells, and its column width is the width of each cell.
/// </summary>
/// <param name="Kind">What the row is.</param>
/// <param name="Node">The node of a header or node row, or the node whose files a grid row holds.</param>
/// <param name="Indent">The column the row's glyph (header and node rows) or first file starts at.</param>
/// <param name="Expanded">Whether a header or node row is expanded. False on a grid row.</param>
/// <param name="Parent">The index of the row this row hangs from: the header or node of a node's grid and child rows, or -1 for a header.</param>
/// <param name="ColumnWidth">The width of each cell of a grid row, in columns: the widest file of the node plus the gap. Zero on other rows.</param>
/// <param name="Cells">The files of a grid row, left to right. Empty on other rows.</param>
internal sealed record RecentRow(
    RecentRowKind Kind,
    RecentTreeNode Node,
    int Indent,
    bool Expanded,
    int Parent,
    int ColumnWidth,
    IReadOnlyList<RecentCell> Cells);

/// <summary>
/// A position on the tree: a row, and for a file the cell of that row. A header or node row has the cell <c>-1</c>.
/// </summary>
/// <param name="Row">The index of the row.</param>
/// <param name="Cell">The index of the file in the row, or -1 on a header or node row.</param>
internal readonly record struct RecentCursor(int Row, int Cell);

/// <summary>What a key does to the collapsed state of the node it was pressed on, besides moving the cursor.</summary>
internal enum RecentEffect
{
    /// <summary>Nothing changes but the cursor.</summary>
    None,

    /// <summary>The node under the cursor is expanded.</summary>
    Expand,

    /// <summary>The node under the cursor is collapsed.</summary>
    Collapse,
}

/// <summary>The result of a key on the tree: where the cursor goes, and the change of the collapsed state it asks for.</summary>
/// <param name="Cursor">The cursor's new position.</param>
/// <param name="Effect">The change of the collapsed state. The caller applies it and makes the layout again.</param>
internal readonly record struct RecentMove(RecentCursor Cursor, RecentEffect Effect);

/// <summary>
/// The rows of the Recent files list, made from its groups (see <see cref="RecentGroup"/>): each group's header, then its root's own files, then
/// its child folders, each folder with its own files and children under it. A collapsed node has no rows under it. The layout is pure: it turns the
/// groups, the width and the collapsed nodes into rows with positions, and the navigation of the cursor over those rows is here too, so that both
/// are tested without a screen.
/// </summary>
/// <remarks>
/// <para>
/// <b>Indentation.</b> A header is at column 0, and a node is indented two columns per depth. A node's own files are a grid one level deeper than
/// the node, so that they sit under its name. Each node's grid has as many columns as fit the width, and every column of it is as wide as the
/// widest file of that node plus <see cref="Gap"/>, so that the columns line up over the node's rows.
/// </para>
/// <para>
/// <b>Cursor.</b> Every row is a place for the cursor, and so is each file of a grid row. Up and Down move between rows and keep the column as near as
/// possible. Left and Right move along the reading order: between the files of a row, and from the end of a row to the next row's first file. Left
/// from the first file of a node's grid goes to the node's row. Left and Right on a header or node row collapse and expand it, and when that is not
/// possible they move to the parent, or to the first child.
/// </para>
/// <para>
/// <b>Filter.</b> A layout made while a filter is set shows every node expanded and does not collapse, because the filter's matches must all be
/// seen. Its <see cref="Expandable"/> is false, so Left on an expanded node moves to its parent instead of collapsing it.
/// </para>
/// </remarks>
internal sealed class RecentLayout
{
    /// <summary>The blank columns between two grid columns, and the minimum room a grid column needs beyond its widest file.</summary>
    internal const int Gap = 2;

    /// <summary>The columns a pin marker takes: the marker and the blank after it. A node with a pinned file reserves them in each of its columns.</summary>
    internal const int PinMarker = 2;

    // The columns one level of indentation takes.
    private const int Step = 2;

    private readonly List<RecentRow> _rows = [];
    private readonly List<RecentCursor> _targets = [];

    private RecentLayout(bool expandable)
    {
        Expandable = expandable;
    }

    /// <summary>The rows, top to bottom.</summary>
    public IReadOnlyList<RecentRow> Rows => _rows;

    /// <summary>
    /// Every place the cursor can be, top to bottom: each row, and each file of a grid row. A header or node row is one place.
    /// </summary>
    public IReadOnlyList<RecentCursor> Targets => _targets;

    /// <summary>Whether the nodes can be collapsed and expanded. False for a layout made while a filter is set.</summary>
    public bool Expandable { get; }

    /// <summary>
    /// Makes the rows of the groups for a width. A node whose key is in <paramref name="collapsed"/> has no rows under it, unless
    /// <paramref name="expandAll"/> is set, which shows every node expanded.
    /// </summary>
    /// <param name="groups">The groups, in the order they are shown.</param>
    /// <param name="width">The width of the list in columns. The grids are as many columns as fit it, and at least one.</param>
    /// <param name="collapsed">The keys of the collapsed nodes.</param>
    /// <param name="expandAll">Whether every node is shown expanded (a filter is set).</param>
    public static RecentLayout Build(IReadOnlyList<RecentGroup> groups, int width, IReadOnlySet<string> collapsed, bool expandAll)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(collapsed);

        var layout = new RecentLayout(expandable: !expandAll);
        foreach (RecentGroup group in groups)
        {
            layout.AddNode(group.Root, indent: 0, parent: -1, header: true, width, collapsed, expandAll);
        }

        layout.MakeTargets();
        return layout;
    }

    /// <summary>The place of the file or node with the identifier, or null when the layout has none.</summary>
    /// <param name="id">The identifier (see <see cref="IdOf"/>).</param>
    public RecentCursor? Find(string id)
    {
        foreach (RecentCursor target in _targets)
        {
            if (IdOf(target) == id)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>
    /// The identifier of a place: the full path of a file, or the key of a header or node. A file's path and a node's key never coincide, as
    /// one is a file and the other a folder.
    /// </summary>
    /// <param name="cursor">The place.</param>
    public string IdOf(RecentCursor cursor)
    {
        RecentRow row = _rows[cursor.Row];
        return row.Kind == RecentRowKind.Files ? row.Cells[cursor.Cell].File.FullPath : row.Node.Key;
    }

    /// <summary>The file at a place, or null on a header or node row.</summary>
    /// <param name="cursor">The place.</param>
    public RecentFileItem? FileAt(RecentCursor cursor)
    {
        RecentRow row = _rows[cursor.Row];
        return row.Kind == RecentRowKind.Files ? row.Cells[cursor.Cell].File : null;
    }

    /// <summary>The index of a place in <see cref="Targets"/>, or -1 when it is not one.</summary>
    /// <param name="cursor">The place.</param>
    public int IndexOf(RecentCursor cursor) => _targets.IndexOf(cursor);

    /// <summary>The place at an index of <see cref="Targets"/>, the index clamped to the places there are.</summary>
    /// <param name="index">The index.</param>
    public RecentCursor At(int index) => _targets[Math.Clamp(index, 0, _targets.Count - 1)];

    /// <summary>The first file of the layout, or null when it has none.</summary>
    public RecentCursor? FirstFile()
    {
        foreach (RecentCursor target in _targets)
        {
            if (FileAt(target) is not null)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>The cell of a grid row that is nearest to a column, or -1 on a header or node row.</summary>
    /// <param name="row">The index of the row.</param>
    /// <param name="column">The column to be near to.</param>
    public int NearestCell(int row, int column)
    {
        RecentRow line = _rows[row];
        if (line.Kind != RecentRowKind.Files)
        {
            return -1;
        }

        int best = 0;
        for (int cell = 1; cell < line.Cells.Count; cell++)
        {
            if (Math.Abs(line.Cells[cell].Column - column) < Math.Abs(line.Cells[best].Column - column))
            {
                best = cell;
            }
        }

        return best;
    }

    /// <summary>The cell of a row under a column, or -1 when the row has none there, as on a header or node row and in the gap after a short row.</summary>
    /// <param name="row">The index of the row.</param>
    /// <param name="column">The column.</param>
    public int CellAt(int row, int column)
    {
        RecentRow line = _rows[row];
        for (int cell = 0; cell < line.Cells.Count; cell++)
        {
            int start = line.Cells[cell].Column;
            if (column >= start && column < start + line.ColumnWidth)
            {
                return cell;
            }
        }

        return -1;
    }

    /// <summary>The place with the same row, at the cell nearest to the column of the given place.</summary>
    /// <param name="row">The index of the row to move to.</param>
    /// <param name="from">The place the cursor comes from. Its column is kept as near as possible.</param>
    private RecentCursor OnRow(int row, RecentCursor from) => new(row, NearestCell(row, ColumnOf(from)));

    /// <summary>Up: the row above, at the nearest column. Nothing happens on the first row.</summary>
    /// <param name="cursor">The current place.</param>
    public RecentCursor Up(RecentCursor cursor) => cursor.Row > 0 ? OnRow(cursor.Row - 1, cursor) : cursor;

    /// <summary>Down: the row below, at the nearest column. Nothing happens on the last row.</summary>
    /// <param name="cursor">The current place.</param>
    public RecentCursor Down(RecentCursor cursor) => cursor.Row < _rows.Count - 1 ? OnRow(cursor.Row + 1, cursor) : cursor;

    /// <summary>PgUp and PgDn: the row <paramref name="rows"/> rows away, clamped to the first and last rows, at the nearest column.</summary>
    /// <param name="cursor">The current place.</param>
    /// <param name="rows">The number of rows to move: negative up, positive down.</param>
    public RecentCursor Page(RecentCursor cursor, int rows) =>
        OnRow(Math.Clamp(cursor.Row + rows, 0, _rows.Count - 1), cursor);

    /// <summary>Home: the first place.</summary>
    public RecentCursor First() => _targets[0];

    /// <summary>End: the last place, which is the last file of the last row, or the last row itself.</summary>
    public RecentCursor Last()
    {
        int row = _rows.Count - 1;
        return new RecentCursor(row, _rows[row].Kind == RecentRowKind.Files ? _rows[row].Cells.Count - 1 : -1);
    }

    /// <summary>
    /// Left. On a file: the file before it in its row, or the last file of the row above when it is the first of its row, or the node's row when
    /// it is the first file of the node's grid. On a header or node row: it collapses the row when it is expanded (see <see cref="Expandable"/>),
    /// else it moves to the parent row.
    /// </summary>
    /// <param name="cursor">The current place.</param>
    public RecentMove Left(RecentCursor cursor)
    {
        RecentRow row = _rows[cursor.Row];
        if (row.Kind == RecentRowKind.Files)
        {
            if (cursor.Cell > 0)
            {
                return Still(cursor.Row, cursor.Cell - 1);
            }

            // The first file of the grid: the row above is the node's own row, or a grid row of the same node.
            if (cursor.Row > 0 && _rows[cursor.Row - 1].Kind == RecentRowKind.Files)
            {
                return Still(cursor.Row - 1, _rows[cursor.Row - 1].Cells.Count - 1);
            }

            return Still(row.Parent, -1);
        }

        if (row.Expanded && Expandable)
        {
            return new RecentMove(cursor, RecentEffect.Collapse);
        }

        return row.Parent >= 0 ? Still(row.Parent, -1) : new RecentMove(cursor, RecentEffect.None);
    }

    /// <summary>
    /// Right. On a file: the file after it in its row, or the first file of the next row, or the next row when it is a node. On a header or node
    /// row: it expands the row when it is collapsed, else it moves to the first child, which is the row below it.
    /// </summary>
    /// <param name="cursor">The current place.</param>
    public RecentMove Right(RecentCursor cursor)
    {
        RecentRow row = _rows[cursor.Row];
        if (row.Kind == RecentRowKind.Files)
        {
            if (cursor.Cell + 1 < row.Cells.Count)
            {
                return Still(cursor.Row, cursor.Cell + 1);
            }

            return cursor.Row + 1 < _rows.Count ? Start(cursor.Row + 1) : new RecentMove(cursor, RecentEffect.None);
        }

        if (!row.Expanded)
        {
            return new RecentMove(cursor, RecentEffect.Expand);
        }

        return cursor.Row + 1 < _rows.Count && _rows[cursor.Row + 1].Parent == cursor.Row
            ? Start(cursor.Row + 1)
            : new RecentMove(cursor, RecentEffect.None);
    }

    /// <summary>Toggles a header or node row, from a click on its glyph (see <see cref="Expandable"/>). Nothing happens on a file.</summary>
    /// <param name="cursor">The current place.</param>
    public RecentMove Toggle(RecentCursor cursor)
    {
        RecentRow row = _rows[cursor.Row];
        if (row.Kind == RecentRowKind.Files || !Expandable)
        {
            return new RecentMove(cursor, RecentEffect.None);
        }

        return new RecentMove(cursor, row.Expanded ? RecentEffect.Collapse : RecentEffect.Expand);
    }

    /// <summary>The path a place shows below the list: a file's full path, a node's folder path, or a header's text, with the home folder as <c>~</c>.</summary>
    /// <param name="cursor">The place.</param>
    /// <param name="home">The home folder.</param>
    public string PathLine(RecentCursor cursor, string home)
    {
        RecentRow row = _rows[cursor.Row];
        if (row.Kind == RecentRowKind.Header)
        {
            return row.Node.Name;
        }

        if (row.Kind == RecentRowKind.Node)
        {
            return DisplayPath(row.Node.Key, home);
        }

        RecentFileItem file = row.Cells[cursor.Cell].File;
        return file.Missing ? $"{DisplayPath(file.FullPath, home)}  (not found)" : DisplayPath(file.FullPath, home);
    }

    /// <summary>
    /// A path as the list shows it: the home folder as <c>~</c>, and <c>/</c> as the separator, as the file path menu shows paths. Only the home
    /// folder itself and the paths under it are shortened.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <param name="home">The home folder, without a trailing separator.</param>
    public static string DisplayPath(string path, string home)
    {
        string slashed = Slashes(path);
        string homeSlashed = Slashes(home);
        if (slashed == homeSlashed)
        {
            return "~";
        }

        return slashed.StartsWith(homeSlashed + "/", StringComparison.Ordinal) ? "~" + slashed[homeSlashed.Length..] : slashed;
    }

    // The place of a file cell, moved to within the row.
    private static RecentMove Still(int row, int cell) => new(new RecentCursor(row, cell), RecentEffect.None);

    // The first place of a row: its first file, or the row itself when it is a header or node row.
    private RecentMove Start(int row) => new(new RecentCursor(row, _rows[row].Kind == RecentRowKind.Files ? 0 : -1), RecentEffect.None);

    // The column a place is at: its file's column, or the indentation of its header or node row.
    private int ColumnOf(RecentCursor cursor)
    {
        RecentRow row = _rows[cursor.Row];
        return row.Kind == RecentRowKind.Files ? row.Cells[cursor.Cell].Column : row.Indent;
    }

    // Adds the rows of a node: its own row, its own files as a grid, then its child nodes. The indentation of a node's child nodes is the
    // same as its grid's, so each node's files sit one level deeper than the node.
    private void AddNode(
        RecentTreeNode node,
        int indent,
        int parent,
        bool header,
        int width,
        IReadOnlySet<string> collapsed,
        bool expandAll)
    {
        bool expanded = expandAll || !collapsed.Contains(node.Key);
        int index = _rows.Count;
        _rows.Add(new RecentRow(header ? RecentRowKind.Header : RecentRowKind.Node, node, indent, expanded, parent, 0, []));
        if (!expanded)
        {
            return;
        }

        AddGrid(node, indent + Step, index, width);
        foreach (RecentTreeNode child in node.Folders)
        {
            AddNode(child, indent + Step, index, header: false, width, collapsed, expandAll);
        }
    }

    // Adds the grid rows of a node's own files. Each column is as wide as the widest file, plus the gap; as many columns as fit the width are
    // used, and at least one.
    private void AddGrid(RecentTreeNode node, int indent, int owner, int width)
    {
        if (node.Files.Count == 0)
        {
            return;
        }

        // A node with a pinned file reserves the marker's room in every column, so that the names line up whether or not they are pinned.
        int marker = node.Files.Any(file => file.Pinned) ? PinMarker : 0;
        int widest = node.Files.Max(file => TextWidth.Columns(file.Directory + file.FileName)) + marker;
        int slot = widest + Gap;
        int columns = Math.Max(1, (width - indent + Gap) / slot);
        for (int start = 0; start < node.Files.Count; start += columns)
        {
            int end = Math.Min(node.Files.Count, start + columns);
            var cells = new List<RecentCell>(end - start);
            for (int file = start; file < end; file++)
            {
                int column = indent + (file - start) * slot;
                cells.Add(new RecentCell(node.Files[file], column, column + marker));
            }

            _rows.Add(new RecentRow(RecentRowKind.Files, node, indent, false, owner, slot, cells));
        }
    }

    // Every row is a place, and each file of a grid row is one too.
    private void MakeTargets()
    {
        for (int row = 0; row < _rows.Count; row++)
        {
            if (_rows[row].Kind != RecentRowKind.Files)
            {
                _targets.Add(new RecentCursor(row, -1));
                continue;
            }

            for (int cell = 0; cell < _rows[row].Cells.Count; cell++)
            {
                _targets.Add(new RecentCursor(row, cell));
            }
        }
    }

    // The path with / separators, as the file path menu shows it.
    private static string Slashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
}
