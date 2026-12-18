using Shared.Core;
using Shared.Tui.Files;
using Termex;

namespace Termex.Tests;

/// <summary>The rows of the Recent list: the group headers, the folder and file rows, the depths, the pins, the missing entries and the matched
/// characters of the filter. No file system is used: the entries are made by a function of the test.</summary>
public sealed class RecentRowsTests
{
    // Synthetic absolute paths: "/" on Linux, "C:\" on Windows. The context is proj, under home.
    private static readonly string Root = OperatingSystem.IsWindows() ? "C:\\" : "/";

    private static string Abs(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static readonly string Home = Abs("home/u");
    private static readonly string Proj = Abs("home/u/proj");
    private static readonly string Src = Path.Combine(Proj, "src");

    // An entry for a path, with a size for a file. The rows take the entry as the function gives it.
    private static FolderEntry Entry(string path, bool isFolder) => new(Path.GetFileName(path), path, isFolder, false, isFolder ? null : 3, null);

    // The rows of the files, made as the list is: the groups of RecentTree, then the rows of them.
    private static IReadOnlyList<GivenRow> Rows(
        IEnumerable<string> files,
        string context,
        string filter = "",
        IEnumerable<string>? pinned = null,
        Func<string, string?>? repoRootOf = null,
        Func<string, bool>? exists = null,
        Func<string, bool>? folderExists = null)
    {
        IReadOnlyList<RecentGroup> groups = RecentTree.Build(
            files.ToList(),
            context,
            repoRootOf ?? (_ => null),
            exists ?? (_ => true),
            folderExists ?? (_ => true),
            new HashSet<string>(pinned ?? [], PathComparison.Comparer),
            Home,
            filter,
            (_, _) => true);
        return RecentRows.Build(groups, Entry);
    }

    // The rows as their depth, whether they are a directory row, and the text shown: the directory part and the name.
    private static (int Depth, bool IsDirectory, string Shown)[] Shape(IReadOnlyList<GivenRow> rows) =>
        rows.Select(row => (row.Depth, row.IsDirectory, row.Label + row.Directory + row.Name)).ToArray();

    [Fact]
    public void The_folder_group_has_a_directory_row_for_its_folder_at_depth_0_and_its_files_one_level_deeper()
    {
        IReadOnlyList<GivenRow> rows = Rows([Path.Combine(Proj, "x.txt"), Path.Combine(Proj, "y.txt")], Proj);

        Assert.Equal(
            [(0, true, "Recent in ~/proj"), (1, false, "x.txt"), (1, false, "y.txt")],
            Shape(rows));
        Assert.Equal(Proj, rows[0].Entry!.FullPath);
        Assert.True(rows[0].Entry!.IsFolder);
        Assert.Equal(Path.Combine(Proj, "x.txt"), rows[1].Entry!.FullPath);
        Assert.False(rows[1].Entry!.IsFolder);
    }

    [Fact]
    public void The_repository_group_is_headed_by_the_path_of_its_root_and_the_root_is_its_entry()
    {
        // The header names the repository by its path, with the home folder as ~, and not by its folder name alone.
        string readme = Path.Combine(Proj, "README.md");
        IReadOnlyList<GivenRow> rows = Rows([readme], Src, repoRootOf: _ => Proj);

        Assert.Equal([(0, true, "Recent in ~/proj"), (1, false, "README.md")], Shape(rows));
        Assert.Equal(Proj, rows[0].Entry!.FullPath);
    }

    [Fact]
    public void The_elsewhere_group_has_a_header_with_no_folder_and_its_file_is_one_level_below_it()
    {
        string loose = Abs("tmp/loose.txt");
        IReadOnlyList<GivenRow> rows = Rows([loose], Proj);

        Assert.Equal(2, rows.Count);
        GivenRow header = rows[0];
        Assert.True(header.IsHeader);
        Assert.Null(header.Entry);
        Assert.Equal("Recent elsewhere", header.Label);
        Assert.Equal(string.Empty, header.Name);
        Assert.False(rows[1].IsDirectory);
        Assert.Equal(1, rows[1].Depth);
        Assert.Equal(loose, rows[1].Entry!.FullPath);
    }

    [Fact]
    public void A_folder_node_is_a_directory_row_keyed_by_its_path_with_its_files_then_its_child_folders_one_level_deeper()
    {
        string[] files =
        [
            Path.Combine(Src, "a1.txt"),
            Path.Combine(Src, "a2.txt"),
            Path.Combine(Src, "a3.txt"),
            Path.Combine(Src, "sub", "s1.txt"),
            Path.Combine(Src, "sub", "s2.txt"),
            Path.Combine(Src, "sub", "s3.txt"),
        ];

        IReadOnlyList<GivenRow> rows = Rows(files, Proj);

        Assert.Equal(
            [
                (0, true, "Recent in ~/proj"),
                (1, true, "src"),
                (2, false, "a1.txt"),
                (2, false, "a2.txt"),
                (2, false, "a3.txt"),
                (2, true, "sub"),
                (3, false, "s1.txt"),
                (3, false, "s2.txt"),
                (3, false, "s3.txt"),
            ],
            Shape(rows));
        Assert.Equal(Src, rows[1].Entry.FullPath);
        Assert.True(rows[1].Entry.IsFolder);
        Assert.Equal(Path.Combine(Src, "sub"), rows[5].Entry.FullPath);
        Assert.True(rows[5].Entry.IsFolder);
    }

    [Fact]
    public void A_file_folded_into_its_node_keeps_its_directory_part_in_the_row()
    {
        string[] files =
        [
            Path.Combine(Src, "a1.txt"),
            Path.Combine(Src, "a2.txt"),
            Path.Combine(Src, "a3.txt"),
            Path.Combine(Src, "inner", "z.txt"),
        ];

        IReadOnlyList<GivenRow> rows = Rows(files, Proj);

        GivenRow zed = rows.Single(row => row.Entry.FullPath == Path.Combine(Src, "inner", "z.txt"));
        Assert.Equal("inner" + Path.DirectorySeparatorChar, zed.Directory.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal("z.txt", zed.Name);
        Assert.Equal(2, zed.Depth);
        Assert.False(zed.IsDirectory);
    }

    [Fact]
    public void A_pinned_file_comes_first_in_its_node_and_is_marked_pinned()
    {
        string x = Path.Combine(Proj, "x.txt");
        string y = Path.Combine(Proj, "y.txt");

        IReadOnlyList<GivenRow> rows = Rows([x, y], Proj, pinned: [y]);

        Assert.Equal([(0, true, "Recent in ~/proj"), (1, false, "y.txt"), (1, false, "x.txt")], Shape(rows));
        Assert.True(rows[1].Pinned);
        Assert.False(rows[2].Pinned);
        Assert.False(rows[0].Pinned);
    }

    [Fact]
    public void A_pinned_folder_is_a_pinned_directory_row_and_a_missing_one_is_faint()
    {
        string gone = Path.Combine(Proj, "gone");
        string x = Path.Combine(Proj, "x.txt");

        IReadOnlyList<GivenRow> rows = Rows([x], Proj, pinned: [gone], folderExists: path => path != gone);

        GivenRow node = rows.Single(row => row.IsDirectory && row.Depth == 1);
        Assert.Equal("gone", node.Name);
        Assert.Equal(gone, node.Entry.FullPath);
        Assert.True(node.Pinned);
        Assert.True(node.Faint);
        Assert.False(rows[0].Faint);
    }

    [Fact]
    public void A_missing_file_is_faint_and_a_present_one_is_not()
    {
        string x = Path.Combine(Proj, "x.txt");
        string y = Path.Combine(Proj, "y.txt");

        IReadOnlyList<GivenRow> rows = Rows([x, y], Proj, exists: path => path != x);

        Assert.True(rows.Single(row => row.Entry.FullPath == x).Faint);
        Assert.False(rows.Single(row => row.Entry.FullPath == y).Faint);
    }

    [Fact]
    public void A_group_row_is_never_pinned_or_faint()
    {
        IReadOnlyList<GivenRow> rows = Rows([Path.Combine(Proj, "x.txt")], Proj, pinned: [Proj]);

        Assert.False(rows[0].Pinned);
        Assert.False(rows[0].Faint);
    }

    [Fact]
    public void With_a_filter_the_name_matches_are_marked_and_the_others_are_left_out()
    {
        string report = Path.Combine(Proj, "Report.txt");
        string other = Path.Combine(Proj, "other.txt");

        IReadOnlyList<GivenRow> rows = Rows([report, other], Proj, filter: "port");

        Assert.Equal([(0, true, "Recent in ~/proj"), (1, false, "Report.txt")], Shape(rows));
        Assert.Equal([2, 3, 4, 5], rows[1].Matched);
    }

    [Fact]
    public void With_words_a_folder_with_three_matches_is_a_group_row_with_its_matches_one_level_deeper_and_the_group_has_its_ordinal()
    {
        string[] files = [Path.Combine(Src, "a1.md"), Path.Combine(Src, "a2.md"), Path.Combine(Src, "a3.md"), Path.Combine(Src, "b.md")];

        IReadOnlyList<GivenRow> rows = Rows(files, Proj, filter: "a");

        Assert.Equal([(0, true, "Recent in ~/proj"), (1, true, "src"), (2, false, "a1.md"), (2, false, "a2.md"), (2, false, "a3.md")], Shape(rows));
        Assert.Equal(0, rows[1].Ordinal);
        Assert.Equal([0], rows[2].Matched);
    }

    [Fact]
    public void A_better_match_of_another_folder_between_two_matches_of_one_folder_is_a_row_between_them_and_nothing_is_grouped()
    {
        // The query a scores a name that starts with it highest, then one with a after a dash, then one with a in the middle of a word. The folder src has
        // two matches, and other's match is between them, so src has no group and each of its matches is a row of its own.
        string[] files = [Path.Combine(Src, "a1.md"), Path.Combine(Proj, "other", "b-a.md"), Path.Combine(Src, "ba3.md")];

        IReadOnlyList<GivenRow> rows = Rows(files, Proj, filter: "a");

        Assert.Equal(
            [(0, true, "Recent in ~/proj"), (1, false, "src/a1.md"), (1, false, "other/b-a.md"), (1, false, "src/ba3.md")],
            Shape(rows));
        Assert.All(rows.Skip(1), row => Assert.Equal(-1, row.Ordinal));
    }

    [Fact]
    public void Three_files_in_three_top_folders_give_a_row_named_root_in_the_tree_and_in_the_runs()
    {
        // The root of a Unix file system is an empty step of the path, so its row is named "/" and not by an empty name (see FolderName). The test uses Unix
        // paths, so it does nothing on Windows.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string[] files = ["/etc/a.txt", "/srv/b.txt", "/opt/c.txt"];

        IReadOnlyList<GivenRow> tree = Rows(files, Proj);
        IReadOnlyList<GivenRow> runs = Rows(files, Proj, filter: "txt");

        GivenRow treeRoot = Assert.Single(tree, row => row.IsDirectory && !row.IsHeader && row.Name == "/");
        Assert.Equal("/", treeRoot.Entry!.FullPath);
        GivenRow runRoot = Assert.Single(runs, row => row.IsDirectory && !row.IsHeader && row.Name == "/");
        Assert.Equal("/", runRoot.Entry!.FullPath);
    }

    [Fact]
    public void The_filter_ignores_case_of_a_lower_case_word_and_marks_the_first_occurrence_only()
    {
        string file = Path.Combine(Proj, "ab_ab.txt");

        IReadOnlyList<GivenRow> rows = Rows([file], Proj, filter: "ab");

        Assert.Equal([0, 1], rows[1].Matched);
    }

    [Fact]
    public void The_matched_characters_of_a_name_are_offset_by_its_directory_part()
    {
        string[] files =
        [
            Path.Combine(Src, "a1.txt"),
            Path.Combine(Src, "a2.txt"),
            Path.Combine(Src, "a3.txt"),
            Path.Combine(Src, "inner", "abc.txt"),
        ];

        IReadOnlyList<GivenRow> rows = Rows(files, Proj, filter: "a");

        GivenRow abc = rows.Single(row => row.Name == "abc.txt");
        Assert.Equal("inner" + Path.DirectorySeparatorChar, abc.Directory.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal([6], abc.Matched);
        Assert.Equal([0], rows.Single(row => row.Name == "a1.txt").Matched);
    }

    [Fact]
    public void Without_a_filter_no_characters_are_matched()
    {
        IReadOnlyList<GivenRow> rows = Rows([Path.Combine(Proj, "x.txt")], Proj);

        Assert.Empty(rows[1].Matched);
    }

    [Fact]
    public void Nothing_is_built_for_an_empty_list()
    {
        Assert.Empty(Rows([], Proj));
    }

    [Fact]
    public void The_entry_of_each_path_is_asked_for_once_with_whether_it_is_a_folder()
    {
        string x = Path.Combine(Src, "x.txt");
        var asked = new List<(string Path, bool IsFolder)>();
        IReadOnlyList<RecentGroup> groups = RecentTree.Build(
            [x], Proj, _ => null, _ => true, _ => true, new HashSet<string>(PathComparison.Comparer), Home, string.Empty, (_, _) => true);

        RecentRows.Build(groups, (path, isFolder) =>
        {
            asked.Add((path, isFolder));
            return Entry(path, isFolder);
        });

        Assert.Equal([(Proj, true), (x, false)], asked);
    }
}
