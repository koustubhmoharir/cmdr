using Termex;

namespace Termex.Tests;

/// <summary>The Recent files tree: the groups, their headers, the recency order, the flattening and the filter. No file system is used.</summary>
public sealed class RecentTreeTests
{
    // Synthetic absolute paths: "/" on Linux, "C:\" on Windows. Every test builds its paths with these helpers.
    private static readonly string Root = OperatingSystem.IsWindows() ? "C:\\" : "/";

    // The drive segment that the Elsewhere group shows first on Windows, and nothing on Linux.
    private static readonly string Drive = OperatingSystem.IsWindows() ? "C:/" : string.Empty;

    private static string Abs(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static readonly string Home = Abs("home/u");
    private static readonly string Proj = Abs("home/u/proj");

    private static RecentTreeNode Folder(RecentTreeNode node, string name) => node.Folders.Single(folder => folder.Name == name);

    private static RecentGroup Group(IReadOnlyList<RecentGroup> groups, RecentGroupKind kind) => groups.Single(group => group.Kind == kind);

    private static string[] FileNames(RecentTreeNode node) => node.Files.Select(file => file.Directory + file.FileName).ToArray();

    // A repository root fake: the given root for the folder and everything under it, and null elsewhere.
    private static Func<string, string?> RepoAt(string repository) =>
        folder => folder == repository || folder.StartsWith(repository + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? repository : null;

    private static IReadOnlyList<RecentGroup> Build(
        IEnumerable<string> files,
        string context,
        Func<string, string?>? repoRootOf = null,
        Func<string, bool>? exists = null,
        string filter = "") =>
        RecentTree.Build(files.ToList(), context, repoRootOf ?? (_ => null), exists ?? (_ => true), Home, filter);

    [Fact]
    public void The_three_groups_come_in_order_with_their_headers()
    {
        string docs = Path.Combine(Proj, "docs");
        string repo = Proj;
        string[] files =
        {
            Path.Combine(docs, "a.md"),
            Path.Combine(repo, "README.md"),
            Abs("home/u/notes/n.md"),
        };

        IReadOnlyList<RecentGroup> groups = Build(files, docs, RepoAt(repo));

        Assert.Equal(
            new[] { RecentGroupKind.Folder, RecentGroupKind.Repository, RecentGroupKind.Elsewhere },
            groups.Select(group => group.Kind));
        Assert.Equal(new[] { "In ~/proj/docs", "In repository proj", "Elsewhere" }, groups.Select(group => group.Header));
        Assert.Equal(new[] { "a.md" }, FileNames(Group(groups, RecentGroupKind.Folder).Root));
        Assert.Equal(new[] { "README.md" }, FileNames(Group(groups, RecentGroupKind.Repository).Root));
        Assert.Equal(RecentGroupKind.Elsewhere.ToString(), Group(groups, RecentGroupKind.Elsewhere).Root.Key);
    }

    [Fact]
    public void Context_that_is_the_repository_root_gives_no_repository_group()
    {
        string[] files = { Path.Combine(Proj, "a.md"), Abs("home/u/other/b.md") };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj, RepoAt(Proj));

        Assert.Equal(new[] { RecentGroupKind.Folder, RecentGroupKind.Elsewhere }, groups.Select(group => group.Kind));
        Assert.Equal("In ~/proj", Group(groups, RecentGroupKind.Folder).Header);
    }

    [Fact]
    public void Without_a_repository_there_is_no_repository_group()
    {
        string[] files = { Path.Combine(Proj, "a.md"), Abs("home/u/other/b.md") };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj);

        Assert.Equal(new[] { RecentGroupKind.Folder, RecentGroupKind.Elsewhere }, groups.Select(group => group.Kind));
    }

    [Fact]
    public void A_file_under_the_repository_but_outside_the_context_is_in_the_repository_group()
    {
        string context = Path.Combine(Proj, "docs");
        string[] files = { Path.Combine(Proj, "src", "x.cs"), Path.Combine(Proj, "docs", "a.md") };

        IReadOnlyList<RecentGroup> groups = Build(files, context, RepoAt(Proj));

        Assert.Equal(new[] { "src/x.cs" }, FileNames(Group(groups, RecentGroupKind.Repository).Root));
        Assert.Equal(new[] { "a.md" }, FileNames(Group(groups, RecentGroupKind.Folder).Root));
    }

    [Fact]
    public void Empty_groups_are_left_out()
    {
        IReadOnlyList<RecentGroup> groups = Build(Array.Empty<string>(), Proj);

        Assert.Empty(groups);
    }

    [Fact]
    public void Files_follow_their_recency_and_child_folders_are_ordered_by_their_most_recent_file()
    {
        string[] files =
        {
            Path.Combine(Proj, "b", "1.md"),
            Path.Combine(Proj, "a", "1.md"),
            Path.Combine(Proj, "b", "2.md"),
            Path.Combine(Proj, "a", "2.md"),
            Path.Combine(Proj, "b", "3.md"),
            Path.Combine(Proj, "a", "3.md"),
        };

        RecentTreeNode root = Build(files, Proj).Single().Root;

        Assert.Equal(new[] { "b", "a" }, root.Folders.Select(folder => folder.Name));
        Assert.Equal(new[] { "1.md", "2.md", "3.md" }, FileNames(Folder(root, "b")));
        Assert.Equal(new[] { "1.md", "2.md", "3.md" }, FileNames(Folder(root, "a")));
    }

    [Fact]
    public void A_folder_with_one_or_two_files_is_dissolved_into_its_parent_with_its_path()
    {
        string[] files =
        {
            Path.Combine(Proj, "sub", "b.md"),
            Path.Combine(Proj, "sub", "c.md"),
            Path.Combine(Proj, "a.md"),
            Path.Combine(Proj, "x", "1.md"),
            Path.Combine(Proj, "x", "2.md"),
            Path.Combine(Proj, "x", "3.md"),
        };

        RecentTreeNode root = Build(files, Proj).Single().Root;

        Assert.Equal(new[] { "sub/b.md", "sub/c.md", "a.md" }, FileNames(root));
        Assert.Equal(new[] { "x" }, root.Folders.Select(folder => folder.Name));
        Assert.Empty(root.Folders.Single().Folders);
    }

    [Fact]
    public void A_folder_with_three_files_keeps_its_node()
    {
        string[] files =
        {
            Path.Combine(Proj, "a.md"),
            Path.Combine(Proj, "sub", "1.md"),
            Path.Combine(Proj, "sub", "2.md"),
            Path.Combine(Proj, "sub", "3.md"),
        };

        RecentTreeNode root = Build(files, Proj).Single().Root;

        Assert.Equal(new[] { "a.md" }, FileNames(root));
        Assert.Equal(new[] { "1.md", "2.md", "3.md" }, FileNames(Folder(root, "sub")));
        Assert.Equal(Path.Combine(Proj, "sub"), Folder(root, "sub").Key);
    }

    [Fact]
    public void A_chain_of_folders_without_files_merges_into_one_named_node()
    {
        string[] files =
        {
            Path.Combine(Proj, "src", "Termex", "a.md"),
            Path.Combine(Proj, "src", "Termex", "b.md"),
            Path.Combine(Proj, "src", "Termex", "c.md"),
        };

        RecentTreeNode root = Build(files, Proj).Single().Root;

        RecentTreeNode merged = Assert.Single(root.Folders);
        Assert.Equal("src/Termex", merged.Name);
        Assert.Equal(Path.Combine(Proj, "src", "Termex"), merged.Key);
        Assert.Equal(new[] { "a.md", "b.md", "c.md" }, FileNames(merged));
        Assert.Empty(root.Files);
    }

    [Fact]
    public void A_folder_with_own_files_is_not_merged_with_its_child()
    {
        string[] files =
        {
            Path.Combine(Proj, "src", "a.md"),
            Path.Combine(Proj, "src", "Termex", "1.md"),
            Path.Combine(Proj, "src", "Termex", "2.md"),
            Path.Combine(Proj, "src", "Termex", "3.md"),
        };

        RecentTreeNode src = Folder(Build(files, Proj).Single().Root, "src");

        Assert.Equal(new[] { "a.md" }, FileNames(src));
        Assert.Equal(new[] { "Termex" }, src.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void A_dissolved_folder_leaves_its_parent_with_own_files_so_the_parent_is_not_merged()
    {
        string[] files =
        {
            Path.Combine(Proj, "n", "s", "1.md"),
            Path.Combine(Proj, "n", "s", "2.md"),
            Path.Combine(Proj, "n", "k", "1.md"),
            Path.Combine(Proj, "n", "k", "2.md"),
            Path.Combine(Proj, "n", "k", "3.md"),
        };

        RecentTreeNode n = Folder(Build(files, Proj).Single().Root, "n");

        Assert.Equal(new[] { "s/1.md", "s/2.md" }, FileNames(n));
        Assert.Equal(new[] { "k" }, n.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void A_dissolved_folder_inside_a_kept_one_keeps_recency_among_the_parent_files()
    {
        string[] files =
        {
            Path.Combine(Proj, "src", "deep", "x.md"),
            Path.Combine(Proj, "src", "Termex", "1.md"),
            Path.Combine(Proj, "src", "a.md"),
            Path.Combine(Proj, "src", "Termex", "2.md"),
            Path.Combine(Proj, "src", "Termex", "3.md"),
        };

        RecentTreeNode src = Folder(Build(files, Proj).Single().Root, "src");

        Assert.Equal(new[] { "deep/x.md", "a.md" }, FileNames(src));
        Assert.Equal(new[] { "Termex" }, src.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void Elsewhere_under_home_shows_the_home_folder_as_tilde()
    {
        string[] files =
        {
            Abs("home/u/notes/1.md"),
            Abs("home/u/notes/2.md"),
            Abs("home/u/notes/3.md"),
            Abs("home/u/loose.md"),
        };

        RecentTreeNode home = Folder(Group(Build(files, Proj), RecentGroupKind.Elsewhere).Root, "~");

        Assert.Equal(Home, home.Key);
        Assert.Equal(new[] { "loose.md" }, FileNames(home));
        RecentTreeNode notes = Assert.Single(home.Folders);
        Assert.Equal("notes", notes.Name);
        Assert.Equal(Abs("home/u/notes"), notes.Key);
        Assert.Equal(new[] { "1.md", "2.md", "3.md" }, FileNames(notes));
    }

    [Fact]
    public void A_home_folder_without_own_files_merges_with_its_child_into_tilde_and_its_path()
    {
        string[] files =
        {
            Abs("home/u/notes/1.md"),
            Abs("home/u/notes/2.md"),
            Abs("home/u/notes/3.md"),
        };

        RecentTreeNode elsewhere = Group(Build(files, Proj), RecentGroupKind.Elsewhere).Root;

        RecentTreeNode merged = Assert.Single(elsewhere.Folders);
        Assert.Equal("~/notes", merged.Name);
        Assert.Equal(Abs("home/u/notes"), merged.Key);
    }

    [Fact]
    public void Elsewhere_outside_home_is_rooted_at_the_file_system_root()
    {
        string[] files = { Abs("srv/data/x.md") };

        RecentGroup elsewhere = Group(Build(files, Proj), RecentGroupKind.Elsewhere);

        Assert.Equal("Elsewhere", elsewhere.Header);
        Assert.Equal(new[] { (OperatingSystem.IsWindows() ? "C:" : string.Empty) + "/srv/data/x.md" }, FileNames(elsewhere.Root));
    }

    [Fact]
    public void The_folder_header_is_tilde_for_home_and_keeps_the_path_of_a_folder_outside_home()
    {
        RecentGroup atHome = Group(Build(new[] { Abs("home/u/a.md") }, Home), RecentGroupKind.Folder);
        RecentGroup outside = Group(Build(new[] { Abs("srv/x/a.md") }, Abs("srv/x")), RecentGroupKind.Folder);

        Assert.Equal("In ~", atHome.Header);
        Assert.Equal($"In {Slashes(Abs("srv/x"))}", outside.Header);
    }

    [Fact]
    public void A_missing_file_is_marked_and_kept()
    {
        string gone = Path.Combine(Proj, "gone.md");
        string here = Path.Combine(Proj, "here.md");

        RecentTreeNode root = Build(new[] { gone, here }, Proj, exists: path => path != gone).Single().Root;

        Assert.Collection(
            root.Files,
            file => Assert.True(file.Missing),
            file => Assert.False(file.Missing));
    }

    [Fact]
    public void A_file_item_carries_its_path_parts_and_a_lower_case_extension()
    {
        string[] files = { Path.Combine(Proj, "sub", "Readme.MD"), Path.Combine(Proj, "sub", "x", "y.txt"), Path.Combine(Proj, "sub", "c.md") };

        RecentTreeNode sub = Folder(Build(files, Proj).Single().Root, "sub");

        RecentFileItem readme = sub.Files[0];
        Assert.Equal(Path.Combine(Proj, "sub", "Readme.MD"), readme.FullPath);
        Assert.Equal(string.Empty, readme.Directory);
        Assert.Equal("Readme.MD", readme.FileName);
        Assert.Equal("md", readme.Extension);
    }

    [Fact]
    public void A_filter_keeps_only_matching_file_names_ignoring_case()
    {
        string[] files =
        {
            Path.Combine(Proj, "Notes.md"),
            Path.Combine(Proj, "a", "readme.txt"),
            Path.Combine(Proj, "a", "notes2.md"),
        };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj, filter: "NOTE");

        RecentGroup folder = Assert.Single(groups);
        Assert.Equal(new[] { "Notes.md", "a/notes2.md" }, FileNames(folder.Root));
        Assert.Empty(folder.Root.Folders);
    }

    [Fact]
    public void A_filter_drops_empty_groups_and_empty_nodes()
    {
        string[] files =
        {
            Path.Combine(Proj, "a", "1.md"),
            Path.Combine(Proj, "a", "2.md"),
            Path.Combine(Proj, "a", "3.md"),
            Path.Combine(Proj, "b", "note1.md"),
            Path.Combine(Proj, "b", "note2.md"),
            Path.Combine(Proj, "b", "note3.md"),
            Abs("srv/other.md"),
        };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj, filter: "note");

        RecentGroup folder = Assert.Single(groups);
        Assert.Equal(RecentGroupKind.Folder, folder.Kind);
        RecentTreeNode b = Assert.Single(folder.Root.Folders);
        Assert.Equal("b", b.Name);
        Assert.Equal(new[] { "note1.md", "note2.md", "note3.md" }, FileNames(b));
    }

    [Fact]
    public void The_flattening_applies_to_the_filtered_files()
    {
        string[] files =
        {
            Path.Combine(Proj, "t", "n1.md"),
            Path.Combine(Proj, "t", "x.md"),
            Path.Combine(Proj, "t", "n2.md"),
        };

        RecentTreeNode root = Build(files, Proj, filter: "n").Single().Root;

        Assert.Equal(new[] { "t/n1.md", "t/n2.md" }, FileNames(root));
        Assert.Empty(root.Folders);
    }

    // The separator of the displayed headers is "/" on every platform.
    private static string Slashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/');
}
