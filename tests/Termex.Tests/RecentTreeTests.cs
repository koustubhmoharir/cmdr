using Shared.Core;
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

    // The files of runs in their order, the groups' files included in place of the groups.
    private static string[] RunFiles(IEnumerable<PathRunEntry<RecentFileItem>> runs)
    {
        var files = new List<string>();
        foreach (PathRunEntry<RecentFileItem> entry in runs)
        {
            if (entry is PathRunItem<RecentFileItem> item)
            {
                files.Add(item.Directory + item.Value.FileName);
            }
            else if (entry is PathRunGroup<RecentFileItem> group)
            {
                files.AddRange(RunFiles(group.Entries));
            }
        }

        return files.ToArray();
    }

    // The groups directly in runs, not the groups inside them.
    private static PathRunGroup<RecentFileItem>[] RunGroups(IEnumerable<PathRunEntry<RecentFileItem>> runs) =>
        runs.OfType<PathRunGroup<RecentFileItem>>().ToArray();

    // A repository root fake: the given root for the folder and everything under it, and null elsewhere.
    private static Func<string, string?> RepoAt(string repository) =>
        folder => folder == repository || folder.StartsWith(repository + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? repository : null;

    private static IReadOnlyList<RecentGroup> Build(
        IEnumerable<string> files,
        string context,
        Func<string, string?>? repoRootOf = null,
        Func<string, bool>? exists = null,
        string filter = "",
        Func<string, bool, bool>? keep = null,
        IEnumerable<string>? pinned = null,
        Func<string, bool>? folderExists = null) =>
        RecentTree.Build(
            files.ToList(),
            context,
            repoRootOf ?? (_ => null),
            exists ?? (_ => true),
            folderExists ?? (_ => true),
            new HashSet<string>(pinned ?? [], PathComparison.Comparer),
            Home,
            filter,
            keep ?? ((_, _) => true));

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
        Assert.Equal(new[] { "Recent in ~/proj/docs", "Recent in ~/proj", "Recent elsewhere" }, groups.Select(group => group.Label + group.Text));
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
        RecentGroup folder = Group(groups, RecentGroupKind.Folder);
        Assert.Equal("Recent in ~/proj", folder.Label + folder.Text);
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

        Assert.Equal("Recent elsewhere", elsewhere.Label + elsewhere.Text);
        Assert.Equal(new[] { (OperatingSystem.IsWindows() ? "C:" : string.Empty) + "/srv/data/x.md" }, FileNames(elsewhere.Root));
    }

    [Fact]
    public void The_folder_header_is_tilde_for_home_and_keeps_the_path_of_a_folder_outside_home()
    {
        RecentGroup atHome = Group(Build(new[] { Abs("home/u/a.md") }, Home), RecentGroupKind.Folder);
        RecentGroup outside = Group(Build(new[] { Abs("srv/x/a.md") }, Abs("srv/x")), RecentGroupKind.Folder);

        Assert.Equal("Recent in ~", atHome.Label + atHome.Text);
        Assert.Equal($"Recent in {Slashes(Abs("srv/x"))}", outside.Label + outside.Text);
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
    public void A_filter_keeps_only_matching_file_names_ignoring_case_of_a_lower_case_word()
    {
        string[] files =
        {
            Path.Combine(Proj, "Notes.md"),
            Path.Combine(Proj, "a", "readme.txt"),
            Path.Combine(Proj, "a", "notes2.md"),
        };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj, filter: "note");

        RecentGroup folder = Assert.Single(groups);
        Assert.Equal(new[] { "Notes.md", "a/notes2.md" }, RunFiles(folder.Runs));
        Assert.Empty(RunGroups(folder.Runs));
        Assert.Null(folder.Root);
    }

    [Fact]
    public void A_filter_drops_empty_groups_and_keeps_a_group_of_three_matches()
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
        PathRunGroup<RecentFileItem> b = Assert.IsType<PathRunGroup<RecentFileItem>>(Assert.Single(folder.Runs));
        Assert.Equal("b", b.Name);
        Assert.Equal(new[] { "note1.md", "note2.md", "note3.md" }, RunFiles(b.Entries));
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

        IReadOnlyList<PathRunEntry<RecentFileItem>> runs = Build(files, Proj, filter: "n").Single().Runs;

        Assert.Equal(new[] { "t/n1.md", "t/n2.md" }, RunFiles(runs));
        Assert.Empty(RunGroups(runs));
    }

    [Fact]
    public void Pinned_files_come_first_in_their_node_and_recency_is_kept_in_each_part()
    {
        string[] files =
        {
            Path.Combine(Proj, "x1.md"),
            Path.Combine(Proj, "x2.md"),
            Path.Combine(Proj, "x3.md"),
            Path.Combine(Proj, "x4.md"),
        };

        RecentTreeNode root = Build(files, Proj, pinned: new[] { files[2], files[3] }).Single().Root;

        Assert.Equal(new[] { "x3.md", "x4.md", "x1.md", "x2.md" }, FileNames(root));
        Assert.Equal(new[] { true, true, false, false }, root.Files.Select(file => file.Pinned));
    }

    [Fact]
    public void A_pinned_folder_with_one_file_keeps_its_node()
    {
        string[] files = { Path.Combine(Proj, "sub", "a.md"), Path.Combine(Proj, "b.md") };

        RecentTreeNode root = Build(files, Proj, pinned: new[] { Path.Combine(Proj, "sub") }).Single().Root;

        RecentTreeNode sub = Folder(root, "sub");
        Assert.True(sub.Pinned);
        Assert.Equal(new[] { "a.md" }, FileNames(sub));
        Assert.Equal(new[] { "b.md" }, FileNames(root));
    }

    [Fact]
    public void An_empty_pinned_folder_shows_in_its_group_and_makes_that_group_visible()
    {
        string docs = Path.Combine(Proj, "docs");
        string[] files = { Path.Combine(docs, "a.md") };

        IReadOnlyList<RecentGroup> groups = Build(files, docs, RepoAt(Proj), pinned: new[] { Path.Combine(Proj, "src") });

        Assert.Equal(new[] { RecentGroupKind.Folder, RecentGroupKind.Repository }, groups.Select(group => group.Kind));
        RecentTreeNode src = Assert.Single(Group(groups, RecentGroupKind.Repository).Root.Folders);
        Assert.Equal("src", src.Name);
        Assert.True(src.Pinned);
        Assert.Empty(src.Files);
        Assert.Empty(src.Folders);
        Assert.False(src.Missing);
    }

    [Fact]
    public void A_pinned_folder_is_not_merged_with_its_child()
    {
        string[] files =
        {
            Path.Combine(Proj, "src", "Termex", "1.md"),
            Path.Combine(Proj, "src", "Termex", "2.md"),
            Path.Combine(Proj, "src", "Termex", "3.md"),
        };

        RecentTreeNode root = Build(files, Proj, pinned: new[] { Path.Combine(Proj, "src") }).Single().Root;

        RecentTreeNode src = Assert.Single(root.Folders);
        Assert.Equal("src", src.Name);
        Assert.True(src.Pinned);
        Assert.Empty(src.Files);
        RecentTreeNode termex = Assert.Single(src.Folders);
        Assert.Equal("Termex", termex.Name);
        Assert.False(termex.Pinned);
    }

    [Fact]
    public void An_unpinned_chain_above_a_pinned_folder_merges_only_down_to_its_parent()
    {
        string pinned = Path.Combine(Proj, "a", "b", "p");

        RecentTreeNode root = Build(new[] { Path.Combine(Proj, "a.md") }, Proj, pinned: new[] { pinned }).Single().Root;

        RecentTreeNode merged = Assert.Single(root.Folders);
        Assert.Equal("a/b", merged.Name);
        Assert.Equal(Path.Combine(Proj, "a", "b"), merged.Key);
        Assert.False(merged.Pinned);
        RecentTreeNode p = Assert.Single(merged.Folders);
        Assert.Equal("p", p.Name);
        Assert.True(p.Pinned);
    }

    [Fact]
    public void Pinned_folders_come_first_among_siblings_and_an_empty_one_follows_the_others_by_path()
    {
        string[] files =
        {
            Path.Combine(Proj, "a", "1.md"),
            Path.Combine(Proj, "a", "2.md"),
            Path.Combine(Proj, "a", "3.md"),
        };
        string[] pinned = { Path.Combine(Proj, "z"), Path.Combine(Proj, "m"), Path.Combine(Proj, "a") };

        RecentTreeNode root = Build(files, Proj, pinned: pinned).Single().Root;

        Assert.Equal(new[] { "a", "m", "z" }, root.Folders.Select(folder => folder.Name));
        Assert.All(root.Folders, folder => Assert.True(folder.Pinned));
    }

    [Fact]
    public void A_pinned_ancestor_of_the_context_goes_to_Elsewhere()
    {
        string docs = Path.Combine(Proj, "docs");

        IReadOnlyList<RecentGroup> groups = Build(new[] { Path.Combine(docs, "a.md") }, docs, pinned: new[] { Proj });

        Assert.Equal(new[] { RecentGroupKind.Folder, RecentGroupKind.Elsewhere }, groups.Select(group => group.Kind));
        Assert.Empty(Group(groups, RecentGroupKind.Folder).Root.Folders);
        RecentTreeNode home = Assert.Single(Group(groups, RecentGroupKind.Elsewhere).Root.Folders);
        Assert.Equal("~", home.Name);
        RecentTreeNode proj = Assert.Single(home.Folders);
        Assert.Equal("proj", proj.Name);
        Assert.True(proj.Pinned);
    }

    [Fact]
    public void A_pinned_ancestor_of_the_context_under_the_repository_goes_to_Elsewhere_not_the_repository_group()
    {
        string docs = Path.Combine(Proj, "docs");
        string[] files = { Path.Combine(docs, "a.md"), Path.Combine(Home, "x.md") };

        IReadOnlyList<RecentGroup> groups = Build(files, docs, RepoAt(Home), pinned: new[] { Proj });

        Assert.Equal(
            new[] { RecentGroupKind.Folder, RecentGroupKind.Repository, RecentGroupKind.Elsewhere },
            groups.Select(group => group.Kind));
        Assert.Equal(new[] { "x.md" }, FileNames(Group(groups, RecentGroupKind.Repository).Root));
        RecentTreeNode home = Assert.Single(Group(groups, RecentGroupKind.Elsewhere).Root.Folders);
        Assert.True(Assert.Single(home.Folders).Pinned);
    }

    [Fact]
    public void A_pinned_repository_root_is_the_root_of_the_repository_group_with_nothing_extra()
    {
        string docs = Path.Combine(Proj, "docs");

        IReadOnlyList<RecentGroup> groups = Build(new[] { Path.Combine(docs, "a.md") }, docs, RepoAt(Proj), pinned: new[] { Proj });

        Assert.Equal(new[] { RecentGroupKind.Folder, RecentGroupKind.Repository }, groups.Select(group => group.Kind));
        RecentTreeNode repository = Group(groups, RecentGroupKind.Repository).Root;
        Assert.False(repository.Pinned);
        Assert.Empty(repository.Files);
        Assert.Empty(repository.Folders);
    }

    [Fact]
    public void A_pinned_context_shows_its_group_with_nothing_extra()
    {
        IReadOnlyList<RecentGroup> groups = Build(Array.Empty<string>(), Proj, pinned: new[] { Proj });

        RecentGroup folder = Assert.Single(groups);
        Assert.Equal(RecentGroupKind.Folder, folder.Kind);
        Assert.Empty(folder.Root.Files);
        Assert.Empty(folder.Root.Folders);
    }

    [Fact]
    public void A_pinned_folder_that_does_not_exist_is_shown_as_missing()
    {
        string gone = Path.Combine(Proj, "gone");
        string here = Path.Combine(Proj, "here");

        RecentTreeNode root = Build(
            new[] { Path.Combine(Proj, "a.md") },
            Proj,
            pinned: new[] { gone, here },
            folderExists: path => path != gone).Single().Root;

        Assert.Collection(
            root.Folders,
            folder =>
            {
                Assert.Equal("gone", folder.Name);
                Assert.True(folder.Pinned);
                Assert.True(folder.Missing);
            },
            folder =>
            {
                Assert.Equal("here", folder.Name);
                Assert.True(folder.Pinned);
                Assert.False(folder.Missing);
            });
    }

    [Fact]
    public void A_filter_shows_the_matching_files_of_pinned_folders_and_no_pinned_folder_nodes()
    {
        // With words the runs have no pinned folders: a matching file shows with its folder as its directory part, and an empty pinned folder is not shown.
        string[] files = { Path.Combine(Proj, "box", "note.md"), Path.Combine(Proj, "other", "x.md") };
        string[] pinned = { Path.Combine(Proj, "empty"), Path.Combine(Proj, "box"), Path.Combine(Proj, "other") };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj, filter: "note", pinned: pinned);

        RecentGroup folder = Assert.Single(groups);
        Assert.Equal(new[] { "box/note.md" }, RunFiles(folder.Runs));
        Assert.Empty(RunGroups(folder.Runs));
    }

    [Fact]
    public void With_words_equal_scores_put_the_pinned_file_first_and_then_the_more_recent_files()
    {
        string[] files = { Path.Combine(Proj, "n1.md"), Path.Combine(Proj, "n2.md"), Path.Combine(Proj, "n3.md") };

        IReadOnlyList<RecentGroup> groups = Build(files, Proj, filter: "n", pinned: [files[1]]);

        Assert.Equal(new[] { "n2.md", "n1.md", "n3.md" }, RunFiles(Assert.Single(groups).Runs));
    }

    [Fact]
    public void A_filter_does_not_show_the_group_of_a_pinned_context_alone()
    {
        IReadOnlyList<RecentGroup> groups = Build(new[] { Path.Combine(Proj, "a.md") }, Proj, filter: "zzz", pinned: new[] { Proj });

        Assert.Empty(groups);
    }

    // The separator of the displayed headers is "/" on every platform.
    private static string Slashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/');
}
