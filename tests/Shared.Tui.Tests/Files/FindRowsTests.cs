using Shared.Core;
using Shared.Tui.Files;

namespace Shared.Tui.Tests.Files;

/// <summary>The rows of search results grouped by folder, the groups' keys, and the mapping of matched positions onto the text shown.</summary>
public sealed class FindRowsTests
{
    // A root that is never read: the rows are built from the paths alone.
    private static readonly string Root = Path.Combine(Path.DirectorySeparatorChar.ToString(), "r");

    [Fact]
    public void Results_in_a_folder_with_three_or_more_matches_are_grouped_under_one_directory_row()
    {
        List<FindRow> rows = FindRows.Runs([Result("docs/x1.txt"), Result("docs/x2.txt"), Result("docs/x3.txt")]);

        Assert.Equal(["docs", "x1.txt", "x2.txt", "x3.txt"], rows.Select(row => row.Name));
        Assert.Equal([0, 1, 1, 1], rows.Select(row => row.Depth));
        Assert.Equal([true, false, false, false], rows.Select(row => row.IsDirectory));
        Assert.Equal(Path.Combine(Root, "docs"), rows[0].Entry!.FullPath);
        Assert.True(rows[0].Entry!.IsFolder);
        Assert.All(rows.Skip(1), row => Assert.Equal(string.Empty, row.Directory));
    }

    [Fact]
    public void A_folder_with_fewer_matches_is_flattened_into_its_parent_with_its_directory_part()
    {
        List<FindRow> rows = FindRows.Runs([Result("x8.txt"), Result("misc/x7.txt")]);

        Assert.Equal(["x8.txt", "x7.txt"], rows.Select(row => row.Name));
        Assert.Equal(["", "misc/"], rows.Select(row => row.Directory));
        Assert.Equal([0, 0], rows.Select(row => row.Depth));
        Assert.DoesNotContain(rows, row => row.IsDirectory);
    }

    [Fact]
    public void The_results_keep_their_order_so_a_folder_split_by_another_folder_is_not_one_group()
    {
        List<FindRow> rows = FindRows.Runs(
            [Result("docs/x1.txt"), Result("src/x2.txt"), Result("docs/x3.txt"), Result("src/x4.txt"), Result("docs/x5.txt"), Result("src/x6.txt")]);

        // No folder has three results in a row, so each result is a row of its own, with its folder as its directory part.
        Assert.Equal(["x1.txt", "x2.txt", "x3.txt", "x4.txt", "x5.txt", "x6.txt"], rows.Select(row => row.Name));
        Assert.Equal(["docs/", "src/", "docs/", "src/", "docs/", "src/"], rows.Select(row => row.Directory));
        Assert.DoesNotContain(rows, row => row.IsDirectory);
    }

    [Fact]
    public void A_chain_of_folders_with_one_child_each_is_one_directory_row_named_by_the_chain()
    {
        List<FindRow> rows = FindRows.Runs([Result("src/Termex/x1.txt"), Result("src/Termex/x2.txt"), Result("src/Termex/x3.txt")]);

        Assert.Equal(["src/Termex", "x1.txt", "x2.txt", "x3.txt"], rows.Select(row => row.Name));
        Assert.Equal(Path.Combine(Root, "src", "Termex"), rows[0].Entry!.FullPath);
        Assert.Equal("Termex", rows[0].Entry!.Name);
    }

    [Fact]
    public void A_folder_that_matched_by_its_own_name_is_a_row_of_its_own_and_its_folder_is_a_group_row_as_well()
    {
        FolderSearchResult folder = Result("docs", folder: true, score: 500, positions: [0]);
        List<FindRow> rows = FindRows.Runs([folder, Result("docs/x1.txt"), Result("docs/x2.txt"), Result("docs/x3.txt")]);

        // The folder is an item like a file, so it is a row that is not a directory row, and the group of its results is a directory row below it.
        Assert.Equal(["docs", "docs", "x1.txt", "x2.txt", "x3.txt"], rows.Select(row => row.Name));
        Assert.Equal([false, true, false, false, false], rows.Select(row => row.IsDirectory));
        Assert.Same(folder.Entry, rows[0].Entry);
        Assert.Equal([0], rows[0].Matched);
        Assert.Equal(0, rows[1].Ordinal);
        Assert.Equal(1, rows[2].Depth);
    }

    [Fact]
    public void A_folder_that_matched_with_fewer_results_is_an_entry_of_its_parent()
    {
        FolderSearchResult folder = Result("misc", folder: true, score: 500, positions: [0, 1]);
        List<FindRow> rows = FindRows.Runs([folder, Result("misc/x7.txt")]);

        Assert.Equal(["misc", "x7.txt"], rows.Select(row => row.Name));
        Assert.Equal(["", "misc/"], rows.Select(row => row.Directory));
        Assert.False(rows[0].IsDirectory);
        Assert.True(rows[0].Entry!.IsFolder);
        Assert.Equal([0, 1], rows[0].Matched);
    }

    [Fact]
    public void Matched_positions_are_shown_on_the_directory_part_and_the_name_and_not_on_the_folders_above()
    {
        // The result runs from the searched folder: "docs/x1.txt" is shown as "x1.txt" in its folder's rows, the part "docs/" is not shown.
        FolderSearchResult inside = Result("docs/x1.txt", positions: [0, 5]);
        FolderSearchResult flattened = Result("misc/x7.txt", positions: [5]);
        List<FindRow> rows = FindRows.Runs([inside, Result("docs/x2.txt"), Result("docs/x3.txt"), flattened]);

        FindRow x1 = rows.Single(row => row.Name == "x1.txt");
        Assert.Equal([0], x1.Matched);
        FindRow x7 = rows.Single(row => row.Name == "x7.txt");
        Assert.Equal("misc/", x7.Directory);
        Assert.Equal([5], x7.Matched);
    }

    [Fact]
    public void Map_positions_moves_them_back_by_the_part_not_shown_and_drops_the_ones_in_it()
    {
        IReadOnlyList<int> mapped = FindRows.MapPositions([0, 3, 9], relativeLength: 10, shownLength: 4);

        Assert.Equal([3], mapped);
        Assert.Equal([0, 3, 9], FindRows.MapPositions([0, 3, 9], relativeLength: 10, shownLength: 10));
        Assert.Empty(FindRows.MapPositions([1], relativeLength: 2, shownLength: 5));
    }

    [Fact]
    public void Visible_leaves_out_the_rows_below_a_collapsed_directory_row_and_keeps_the_rest()
    {
        List<FindRow> rows = FindRows.Runs(
            [Result("docs/x1.txt"), Result("docs/x2.txt"), Result("docs/x3.txt"), Result("src/Termex/y1.txt"), Result("src/Termex/y2.txt"), Result("src/Termex/y3.txt"), Result("x9.txt")]);
        string docs = Path.Combine(Root, "docs");

        List<FindRow> shown = FindRows.Visible(rows, new HashSet<string>([docs], PathComparison.Comparer));

        Assert.DoesNotContain(shown, row => row.Name is "x1.txt" or "x2.txt" or "x3.txt");
        Assert.Contains(shown, row => row.Name == "docs" && row.IsDirectory);
        Assert.Contains(shown, row => row.Name == "src/Termex");
        Assert.Equal(rows.Count - 3, shown.Count);
    }

    [Fact]
    public void Two_groups_of_one_folder_collapse_on_their_own()
    {
        // The folder a has two groups, the second one after the item b/4, which is too small to be a group: the first group is "a", the second is "a" with
        // the ordinal 1. Collapsing the first hides its three items and leaves the second group shown with its items.
        List<FindRow> rows = FindRows.Runs(
            [Result("a/1.txt"), Result("a/2.txt"), Result("a/3.txt"), Result("b/4.txt"), Result("a/5.txt"), Result("a/6.txt"), Result("a/7.txt")]);
        string a = Path.Combine(Root, "a");

        Assert.Equal([0, 1], rows.Where(row => row.IsDirectory).Select(row => row.Ordinal));
        Assert.Equal(a + "#1", FindRows.CollapseKey(rows.Where(row => row.IsDirectory).ElementAt(1)));

        List<FindRow> shown = FindRows.Visible(rows, new HashSet<string>([a], PathComparison.Comparer));

        Assert.DoesNotContain(shown, row => row.Name is "1.txt" or "2.txt" or "3.txt");
        Assert.Contains(shown, row => row.IsDirectory && row.Ordinal == 1);
        Assert.Contains(shown, row => row.Name == "5.txt");
        Assert.Equal(rows.Count - 3, shown.Count);
    }

    [Fact]
    public void A_header_with_no_folder_is_collapsed_by_its_own_key()
    {
        var header = new FindRow(null, 0, true, string.Empty, "Recent elsewhere", [], IsHeader: true, Label: "Recent elsewhere");
        var file = new FindRow(new FolderEntry("f.txt", Path.Combine(Root, "f.txt"), false, false, 1, null), 1, false, string.Empty, "f.txt", []);

        Assert.Equal(FindRows.NoFolderKey, FindRows.CollapseKey(header));
        Assert.Empty(FindRows.Visible([header, file], new HashSet<string>([FindRows.NoFolderKey])).Where(row => row.Name == "f.txt"));
    }

    [Fact]
    public void A_plain_listing_is_one_row_per_entry_at_depth_zero()
    {
        List<FindRow> rows = FindRows.Plain([new FolderEntry("a", Path.Combine(Root, "a"), false, false, 1, null)]);

        Assert.Equal(["a"], rows.Select(row => row.Name));
        Assert.Equal([0], rows.Select(row => row.Depth));
        Assert.False(rows[0].IsDirectory);
    }

    [Fact]
    public void Content_files_have_their_lines_below_them_one_level_deeper_and_their_line_count()
    {
        List<FindRow> rows = FindRows.GroupContent([ContentFile("docs/a.txt", (3, "x"), (5, "y")), ContentFile("x.txt", (1, "z"))]);

        Assert.Equal([2, 0, 0, 1, 0], rows.Select(row => row.LineCount));
        Assert.Equal([0, 1, 1, 0, 1], rows.Select(row => row.Depth));
        Assert.Equal(["a.txt", "x.txt"], rows.Where(row => row.Line is null).Select(row => row.Name));
        Assert.Equal([3, 5, 1], rows.Where(row => row.Line is not null).Select(row => row.Line!.LineNumber));
        Assert.Same(rows[0].Entry, rows[1].Entry);
        Assert.All(rows.Where(row => row.Line is not null), row => Assert.False(row.IsDirectory));
        Assert.Equal("docs/", rows[0].Directory);
    }

    [Fact]
    public void Content_files_in_a_folder_with_three_or_more_files_sit_under_a_directory_row_in_the_order_of_the_search()
    {
        List<FindRow> rows = FindRows.GroupContent(
            [ContentFile("docs/a1.txt", (1, "x")), ContentFile("docs/a2.txt", (1, "x")), ContentFile("docs/a3.txt", (1, "x")), ContentFile("top.txt", (2, "x"))]);

        Assert.Equal(["docs", "a1.txt", "", "a2.txt", "", "a3.txt", "", "top.txt", ""], rows.Select(row => row.Name));
        Assert.Equal([0, 1, 2, 1, 2, 1, 2, 0, 1], rows.Select(row => row.Depth));
        Assert.True(rows[0].IsDirectory);
        Assert.Equal(0, rows[0].LineCount);
    }

    [Fact]
    public void Visible_hides_the_lines_of_a_collapsed_file_row_and_keeps_the_rows_after_it()
    {
        List<FindRow> rows = FindRows.GroupContent([ContentFile("docs/a.txt", (3, "x"), (5, "y")), ContentFile("x.txt", (1, "z"))]);
        string file = Path.Combine(Root, "docs", "a.txt");

        List<FindRow> shown = FindRows.Visible(rows, new HashSet<string>([file], PathComparison.Comparer));

        Assert.Equal(["a.txt", "x.txt", ""], shown.Select(row => row.Name));
        Assert.Equal(3, shown.Count);
    }

    [Fact]
    public void Only_a_directory_row_or_a_file_with_lines_can_be_collapsed()
    {
        List<FindRow> rows = FindRows.GroupContent([ContentFile("docs/a.txt", (3, "x")), ContentFile("x.txt", (1, "z"))]);

        Assert.True(FindRows.CanCollapse(rows[0]));
        Assert.False(FindRows.CanCollapse(rows[1]));
        Assert.False(FindRows.CanCollapse(FindRows.Plain([new FolderEntry("p", Path.Combine(Root, "p"), false, false, 1, null)])[0]));
    }

    // A content file of a search: its path relative to the root, and the lines it matched, each given by its number and text.
    private static ContentFileMatch ContentFile(string relative, params (int Number, string Text)[] lines)
    {
        string path = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        var entry = new FolderEntry(Path.GetFileName(path), path, false, false, 0, null);
        ContentLine[] matched = lines.Select(line => new ContentLine(line.Number, line.Text, 0, [new SearchMatch(0, 1)])).ToArray();
        return new ContentFileMatch(entry, relative, matched);
    }

    // A result of a search: its path relative to the root, and the positions matched in it. The entry is named by the last part of its path.
    private static FolderSearchResult Result(string relative, bool folder = false, int score = 100, int[]? positions = null)
    {
        string path = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        var entry = new FolderEntry(Path.GetFileName(path), path, folder, false, folder ? null : 0, null);
        return new FolderSearchResult(entry, relative, score, positions ?? []);
    }
}
