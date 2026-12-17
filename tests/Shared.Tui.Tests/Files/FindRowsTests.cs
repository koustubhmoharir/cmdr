using Shared.Core;
using Shared.Tui.Files;

namespace Shared.Tui.Tests.Files;

/// <summary>The rows of search results grouped by folder, and the mapping of matched positions onto the text shown.</summary>
public sealed class FindRowsTests
{
    // A root that is never read: the rows are built from the paths alone.
    private static readonly string Root = Path.Combine(Path.DirectorySeparatorChar.ToString(), "r");

    [Fact]
    public void Results_in_a_folder_with_three_or_more_matches_are_grouped_under_one_directory_row()
    {
        List<FindRow> rows = FindRows.Group([Result("docs/x1.txt"), Result("docs/x2.txt"), Result("docs/x3.txt")]);

        Assert.Equal(["docs", "x1.txt", "x2.txt", "x3.txt"], rows.Select(row => row.Name));
        Assert.Equal([0, 1, 1, 1], rows.Select(row => row.Depth));
        Assert.Equal([true, false, false, false], rows.Select(row => row.IsDirectory));
        Assert.Equal(Path.Combine(Root, "docs"), rows[0].Entry.FullPath);
        Assert.True(rows[0].Entry.IsFolder);
        Assert.All(rows.Skip(1), row => Assert.Equal(string.Empty, row.Directory));
    }

    [Fact]
    public void A_folder_with_fewer_matches_is_flattened_into_its_parent_with_its_directory_part()
    {
        List<FindRow> rows = FindRows.Group([Result("x8.txt"), Result("misc/x7.txt")]);

        Assert.Equal(["x8.txt", "x7.txt"], rows.Select(row => row.Name));
        Assert.Equal(["", "misc/"], rows.Select(row => row.Directory));
        Assert.Equal([0, 0], rows.Select(row => row.Depth));
        Assert.DoesNotContain(rows, row => row.IsDirectory);
    }

    [Fact]
    public void Groups_come_in_the_order_of_their_best_result_and_the_results_in_a_group_by_score()
    {
        List<FindRow> rows = FindRows.Group(
            [Result("docs/x1.txt"), Result("src/x2.txt"), Result("docs/x3.txt"), Result("src/x4.txt"), Result("docs/x5.txt"), Result("src/x6.txt")]);

        Assert.Equal(["docs", "x1.txt", "x3.txt", "x5.txt", "src", "x2.txt", "x4.txt", "x6.txt"], rows.Select(row => row.Name));
    }

    [Fact]
    public void A_chain_of_folders_with_one_child_each_is_one_directory_row_named_by_the_chain()
    {
        List<FindRow> rows = FindRows.Group([Result("src/Termex/x1.txt"), Result("src/Termex/x2.txt"), Result("src/Termex/x3.txt")]);

        Assert.Equal(["src/Termex", "x1.txt", "x2.txt", "x3.txt"], rows.Select(row => row.Name));
        Assert.Equal(Path.Combine(Root, "src", "Termex"), rows[0].Entry.FullPath);
        Assert.Equal("Termex", rows[0].Entry.Name);
    }

    [Fact]
    public void A_folder_that_matched_by_its_own_name_is_its_directory_row_once_with_its_matches()
    {
        FolderSearchResult folder = Result("docs", folder: true, score: 500, positions: [0]);
        List<FindRow> rows = FindRows.Group([folder, Result("docs/x1.txt"), Result("docs/x2.txt"), Result("docs/x3.txt")]);

        FindRow[] directories = rows.Where(row => row.IsDirectory).ToArray();
        Assert.Single(directories);
        Assert.Equal(["docs", "x1.txt", "x2.txt", "x3.txt"], rows.Select(row => row.Name));
        Assert.Same(folder.Entry, directories[0].Entry);
        Assert.Equal([0], directories[0].Matched);
    }

    [Fact]
    public void A_folder_that_matched_without_a_directory_row_is_an_entry_of_its_parent()
    {
        FolderSearchResult folder = Result("misc", folder: true, score: 500, positions: [0, 1]);
        List<FindRow> rows = FindRows.Group([folder, Result("misc/x7.txt")]);

        Assert.Equal(["misc", "x7.txt"], rows.Select(row => row.Name));
        Assert.Equal(["", "misc/"], rows.Select(row => row.Directory));
        Assert.False(rows[0].IsDirectory);
        Assert.True(rows[0].Entry.IsFolder);
        Assert.Equal([0, 1], rows[0].Matched);
    }

    [Fact]
    public void Matched_positions_are_shown_on_the_directory_part_and_the_name_and_not_on_the_folders_above()
    {
        // The result runs from the searched folder: "docs/x1.txt" is shown as "x1.txt" in its folder's rows, the part "docs/" is not shown.
        FolderSearchResult inside = Result("docs/x1.txt", positions: [0, 5]);
        FolderSearchResult flattened = Result("misc/x7.txt", positions: [5]);
        List<FindRow> rows = FindRows.Group([inside, Result("docs/x2.txt"), Result("docs/x3.txt"), flattened]);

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
        List<FindRow> rows = FindRows.Group(
            [Result("docs/x1.txt"), Result("docs/x2.txt"), Result("docs/x3.txt"), Result("src/Termex/y1.txt"), Result("src/Termex/y2.txt"), Result("src/Termex/y3.txt"), Result("x9.txt")]);
        string docs = Path.Combine(Root, "docs");

        List<FindRow> shown = FindRows.Visible(rows, new HashSet<string>([docs], PathComparison.Comparer));

        Assert.DoesNotContain(shown, row => row.Name is "x1.txt" or "x2.txt" or "x3.txt");
        Assert.Contains(shown, row => row.Name == "docs" && row.IsDirectory);
        Assert.Contains(shown, row => row.Name == "src/Termex");
        Assert.Equal(rows.Count - 3, shown.Count);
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
