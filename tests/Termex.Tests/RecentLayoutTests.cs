using Termex;

namespace Termex.Tests;

/// <summary>
/// The rows of the Recent files tree and the cursor over them: the grids and their columns, the collapsed nodes, the moves of the keys, the path
/// line and the filter. No screen and no file system are used.
/// </summary>
public sealed class RecentLayoutTests
{
    // Synthetic absolute paths: "/" on Linux, "C:\" on Windows. The context is proj, under home; the files are in its src folder.
    private static readonly string Root = OperatingSystem.IsWindows() ? "C:\\" : "/";
    private static readonly string Home = Path.Combine(Root, "home", "u");
    private static readonly string Proj = Path.Combine(Home, "proj");
    private static readonly string SrcKey = Path.Combine(Proj, "src");

    // Five files of one width in src, most recent first. Their slot is the width of "a1.cs" plus the gap.
    private static readonly string[] FiveFiles = new[] { "a1.cs", "a2.cs", "a3.cs", "a4.cs", "a5.cs" }.Select(name => Path.Combine(SrcKey, name)).ToArray();

    // The width at which the five files make two columns and then three rows: 4 columns of indent, and 7 columns per slot.
    private const int TwoColumns = 18;

    private static RecentLayout Layout(
        IEnumerable<string> files,
        int width,
        IReadOnlySet<string>? collapsed = null,
        bool expandAll = false,
        string filter = "",
        Func<string, bool>? exists = null,
        IReadOnlySet<string>? pinned = null)
    {
        IReadOnlyList<RecentGroup> groups = RecentTree.Build(
            files.ToList(), Proj, _ => null, exists ?? (_ => true), _ => true, pinned ?? new HashSet<string>(), Home, filter);
        return RecentLayout.Build(groups, width, collapsed ?? new HashSet<string>(), expandAll);
    }

    [Fact]
    public void A_folder_with_files_is_a_header_a_node_and_grid_rows()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(
            new[] { RecentRowKind.Header, RecentRowKind.Node, RecentRowKind.Files, RecentRowKind.Files, RecentRowKind.Files },
            layout.Rows.Select(row => row.Kind));
        Assert.Equal("In ~/proj", layout.Rows[0].Node.Name);
        Assert.Equal("src", layout.Rows[1].Node.Name);
        Assert.Equal(2, layout.Rows[1].Indent);
        Assert.Equal(4, layout.Rows[2].Indent);
        Assert.Equal(new[] { 2, 2, 1 }, layout.Rows.Where(row => row.Kind == RecentRowKind.Files).Select(row => row.Cells.Count));
    }

    [Fact]
    public void The_grid_has_as_many_columns_as_fit_and_wraps_row_by_row()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        RecentRow first = layout.Rows[2];
        Assert.Equal(new[] { 4, 11 }, first.Cells.Select(cell => cell.Column));
        Assert.Equal(new[] { "a1.cs", "a2.cs" }, first.Cells.Select(cell => cell.File.FileName));
        Assert.Equal(new[] { "a3.cs", "a4.cs" }, layout.Rows[3].Cells.Select(cell => cell.File.FileName));
        Assert.Equal("a5.cs", layout.Rows[4].Cells.Single().File.FileName);
    }

    [Fact]
    public void A_wider_list_fits_more_columns()
    {
        RecentLayout layout = Layout(FiveFiles, 30);

        Assert.Equal(new[] { 4, 11, 18, 25 }, layout.Rows[2].Cells.Select(cell => cell.Column));
        Assert.Equal("a5.cs", layout.Rows[3].Cells.Single().File.FileName);
    }

    [Fact]
    public void A_list_too_narrow_for_two_columns_still_has_one_column()
    {
        RecentLayout layout = Layout(FiveFiles, 2);

        Assert.Equal(5, layout.Rows.Count(row => row.Kind == RecentRowKind.Files));
        Assert.All(layout.Rows.Where(row => row.Kind == RecentRowKind.Files), row => Assert.Single(row.Cells));
    }

    [Fact]
    public void Every_column_is_as_wide_as_the_widest_file_of_its_node_plus_the_gap()
    {
        string[] files =
        {
            Path.Combine(SrcKey, "a.cs"),
            Path.Combine(SrcKey, "longer_name.cs"),
            Path.Combine(SrcKey, "b.md"),
        };

        RecentLayout layout = Layout(files, 80);

        // Wide enough for the three files in one grid row, so the columns can be compared within it.
        RecentRow row = layout.Rows[2];
        int slot = "longer_name.cs".Length + RecentLayout.Gap;
        Assert.Equal(3, row.Cells.Count);
        Assert.Equal(slot, row.ColumnWidth);
        Assert.Equal(new[] { 4, 4 + slot, 4 + 2 * slot }, row.Cells.Select(cell => cell.Column));
    }

    [Fact]
    public void A_collapsed_node_hides_its_files_and_children()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns, collapsed: new HashSet<string> { SrcKey });

        Assert.Equal(new[] { RecentRowKind.Header, RecentRowKind.Node }, layout.Rows.Select(row => row.Kind));
        Assert.False(layout.Rows[1].Expanded);
        Assert.Equal(2, layout.Targets.Count);
    }

    [Fact]
    public void Expand_all_shows_a_collapsed_node_expanded_and_cannot_collapse_it()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns, collapsed: new HashSet<string> { SrcKey }, expandAll: true);

        Assert.Equal(5, layout.Rows.Count);
        Assert.True(layout.Rows[1].Expanded);
        Assert.False(layout.Expandable);
    }

    [Fact]
    public void Down_keeps_the_column_as_near_as_possible()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);
        var second = new RecentCursor(2, 1);

        RecentCursor down = layout.Down(second);
        Assert.Equal(new RecentCursor(3, 1), down);

        // The last row has one file, so the nearest one to the second column is its first.
        Assert.Equal(new RecentCursor(4, 0), layout.Down(down));
        Assert.Equal(new RecentCursor(3, 0), layout.Up(new RecentCursor(4, 0)));
    }

    [Fact]
    public void Up_on_the_first_row_and_Down_on_the_last_stay_where_they_are()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(new RecentCursor(0, -1), layout.Up(new RecentCursor(0, -1)));
        Assert.Equal(new RecentCursor(4, 0), layout.Down(new RecentCursor(4, 0)));
    }

    [Fact]
    public void Right_at_the_end_of_a_row_goes_to_the_next_rows_first_file()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(new RecentMove(new RecentCursor(2, 1), RecentEffect.None), layout.Right(new RecentCursor(2, 0)));
        Assert.Equal(new RecentCursor(3, 0), layout.Right(new RecentCursor(2, 1)).Cursor);
        Assert.Equal(new RecentCursor(4, 0), layout.Right(new RecentCursor(3, 1)).Cursor);
    }

    [Fact]
    public void Left_at_the_first_file_of_a_row_goes_to_the_last_file_of_the_row_above()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(new RecentCursor(2, 1), layout.Left(new RecentCursor(3, 0)).Cursor);
    }

    [Fact]
    public void Left_at_the_first_file_of_the_node_goes_to_the_node_row()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        RecentMove move = layout.Left(new RecentCursor(2, 0));

        Assert.Equal(new RecentCursor(1, -1), move.Cursor);
        Assert.Equal(RecentEffect.None, move.Effect);
    }

    [Fact]
    public void Left_on_an_expanded_node_collapses_it_and_on_a_collapsed_node_moves_to_its_parent()
    {
        RecentLayout expanded = Layout(FiveFiles, TwoColumns);
        RecentMove collapse = expanded.Left(new RecentCursor(1, -1));
        Assert.Equal(RecentEffect.Collapse, collapse.Effect);
        Assert.Equal(new RecentCursor(1, -1), collapse.Cursor);

        RecentLayout collapsed = Layout(FiveFiles, TwoColumns, collapsed: new HashSet<string> { SrcKey });
        RecentMove parent = collapsed.Left(new RecentCursor(1, -1));
        Assert.Equal(new RecentCursor(0, -1), parent.Cursor);
        Assert.Equal(RecentEffect.None, parent.Effect);
    }

    [Fact]
    public void Left_on_a_collapsed_header_does_nothing()
    {
        // The header's key is the kind's name, which is what a collapsed group is keyed by.
        RecentLayout layout = Layout(FiveFiles, TwoColumns, collapsed: new HashSet<string> { RecentGroupKind.Folder.ToString() });

        RecentMove move = layout.Left(new RecentCursor(0, -1));
        Assert.Equal(RecentEffect.None, move.Effect);
        Assert.Equal(new RecentCursor(0, -1), move.Cursor);
    }

    [Fact]
    public void Right_on_a_collapsed_node_expands_it_and_on_an_expanded_one_moves_to_its_first_child()
    {
        RecentLayout collapsed = Layout(FiveFiles, TwoColumns, collapsed: new HashSet<string> { SrcKey });
        RecentMove expand = collapsed.Right(new RecentCursor(1, -1));
        Assert.Equal(RecentEffect.Expand, expand.Effect);
        Assert.Equal(new RecentCursor(1, -1), expand.Cursor);

        RecentLayout expanded = Layout(FiveFiles, TwoColumns);
        Assert.Equal(new RecentCursor(2, 0), expanded.Right(new RecentCursor(1, -1)).Cursor);
        Assert.Equal(new RecentCursor(1, -1), expanded.Right(new RecentCursor(0, -1)).Cursor);
    }

    [Fact]
    public void Toggle_collapses_a_node_and_does_nothing_on_a_file()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(RecentEffect.Collapse, layout.Toggle(new RecentCursor(1, -1)).Effect);
        Assert.Equal(RecentEffect.None, layout.Toggle(new RecentCursor(2, 0)).Effect);
    }

    [Fact]
    public void A_node_with_a_pinned_file_reserves_the_marker_room_in_every_column_and_the_pinned_file_comes_first()
    {
        // The marker takes two columns, so a column is the widest file plus the marker and the gap: 9 columns, two of them in 22.
        RecentLayout layout = Layout(FiveFiles, 22, pinned: new HashSet<string> { FiveFiles[1] });

        RecentRow first = layout.Rows[2];
        Assert.Equal(new[] { "a2.cs", "a1.cs" }, first.Cells.Select(cell => cell.File.FileName));
        Assert.Equal(9, first.ColumnWidth);
        Assert.Equal(new[] { 4, 13 }, first.Cells.Select(cell => cell.Column));
        Assert.Equal(new[] { 6, 15 }, first.Cells.Select(cell => cell.Text));
        Assert.True(first.Cells[0].File.Pinned);
        Assert.False(first.Cells[1].File.Pinned);
    }

    [Fact]
    public void In_a_filtered_layout_Left_on_a_node_moves_to_its_parent_instead_of_collapsing()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns, expandAll: true, filter: "a");

        RecentMove move = layout.Left(new RecentCursor(1, -1));

        Assert.Equal(new RecentCursor(0, -1), move.Cursor);
        Assert.Equal(RecentEffect.None, move.Effect);
        Assert.Equal(RecentEffect.None, layout.Toggle(new RecentCursor(1, -1)).Effect);
    }

    [Fact]
    public void A_filter_keeps_only_the_matching_files_and_they_are_found_in_their_folder_rows()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns, expandAll: true, filter: "3");

        // One match is below the three files a node needs, so it moves up to the group, with its folder as its directory.
        Assert.Equal(new[] { RecentRowKind.Header, RecentRowKind.Files }, layout.Rows.Select(row => row.Kind));
        RecentFileItem match = layout.FileAt(layout.FirstFile()!.Value)!;
        Assert.Equal("a3.cs", match.FileName);
        Assert.Equal("src/", match.Directory);
    }

    [Fact]
    public void The_first_file_is_the_most_recent_one_and_Find_returns_the_same_place()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        RecentCursor first = layout.FirstFile()!.Value;
        Assert.Equal(new RecentCursor(2, 0), first);
        Assert.Equal(first, layout.Find(layout.IdOf(first)));
        Assert.Equal(new RecentCursor(1, -1), layout.Find(SrcKey));
        Assert.Null(layout.Find(Path.Combine(SrcKey, "missing.cs")));
    }

    [Fact]
    public void Home_and_End_go_to_the_first_place_and_the_last_file()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(new RecentCursor(0, -1), layout.First());
        Assert.Equal(new RecentCursor(4, 0), layout.Last());
    }

    [Fact]
    public void Page_moves_by_rows_and_stops_at_the_first_and_last_rows()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(new RecentCursor(4, 0), layout.Page(new RecentCursor(1, -1), 10));
        Assert.Equal(new RecentCursor(0, -1), layout.Page(new RecentCursor(3, 0), -10));
    }

    [Fact]
    public void A_click_on_a_column_finds_its_cell_and_a_gap_finds_none()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal(0, layout.CellAt(2, 4));
        Assert.Equal(1, layout.CellAt(2, 12));
        Assert.Equal(-1, layout.CellAt(2, 3));
        Assert.Equal(-1, layout.CellAt(1, 4));
    }

    [Fact]
    public void The_path_line_shows_a_file_with_home_as_tilde_and_marks_a_missing_one()
    {
        string missing = FiveFiles[0];
        RecentLayout layout = Layout(FiveFiles, TwoColumns, exists: path => path != missing);

        Assert.Equal("~/proj/src/a2.cs", layout.PathLine(new RecentCursor(2, 1), Home));
        Assert.Equal("~/proj/src/a1.cs  (not found)", layout.PathLine(new RecentCursor(2, 0), Home));
    }

    [Fact]
    public void The_path_line_of_a_node_is_its_folder_and_of_a_header_its_text()
    {
        RecentLayout layout = Layout(FiveFiles, TwoColumns);

        Assert.Equal("~/proj/src", layout.PathLine(new RecentCursor(1, -1), Home));
        Assert.Equal("In ~/proj", layout.PathLine(new RecentCursor(0, -1), Home));
    }

    [Fact]
    public void DisplayPath_shortens_only_the_home_folder_and_its_paths()
    {
        Assert.Equal("~", RecentLayout.DisplayPath(Home, Home));
        Assert.Equal("~/proj/x.md", RecentLayout.DisplayPath(Path.Combine(Proj, "x.md"), Home));
        Assert.Equal(Path.Combine(Root, "etc", "hosts").Replace('\\', '/'), RecentLayout.DisplayPath(Path.Combine(Root, "etc", "hosts"), Home));
    }
}
