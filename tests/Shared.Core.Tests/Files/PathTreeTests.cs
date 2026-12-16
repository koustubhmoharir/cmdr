using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>The generic folder tree: placement, pins, ordering and the flattening rules. Paths are plain strings, so no file system is used.</summary>
public class PathTreeTests
{
    private static PathItem<string> Item(string value, int order, params string[] folders) =>
        new(value, Folders(folders), order, Pinned: false);

    private static PathItem<string> PinnedItem(string value, int order, params string[] folders) =>
        new(value, Folders(folders), order, Pinned: true);

    // The steps of a folder path given by its names, from the base down. Each step's full path is the names joined with "/" down to it.
    private static List<PathStep> Folders(params string[] names)
    {
        var steps = new List<PathStep>();
        string full = string.Empty;
        foreach (string name in names)
        {
            full = steps.Count == 0 ? name : full + "/" + name;
            steps.Add(new PathStep(name, full));
        }

        return steps;
    }

    private static PathNode<string> Build(IEnumerable<PathItem<string>> items, params IReadOnlyList<PathStep>[] pins) =>
        PathTree.Build(items, pins);

    private static PathNode<string> Folder(PathNode<string> node, string name) => node.Folders.Single(folder => folder.Name == name);

    private static string[] Values(PathNode<string> node) => node.Files.Select(file => file.Directory + file.Value).ToArray();

    [Fact]
    public void Items_are_placed_under_their_folder_steps_and_the_base_holds_the_ones_without_steps()
    {
        PathNode<string> root = Build([Item("top", 0), Item("a1", 1, "a"), Item("a2", 2, "a"), Item("a3", 3, "a")]);

        Assert.Equal(new[] { "top" }, Values(root));
        PathNode<string> a = Folder(root, "a");
        Assert.Equal("a", a.FullPath);
        Assert.Equal(new[] { "a1", "a2", "a3" }, Values(a));
        Assert.Empty(a.Folders);
    }

    [Fact]
    public void The_base_node_has_an_empty_path_and_name_and_is_not_pinned()
    {
        PathNode<string> root = Build([Item("x", 0, "a"), Item("y", 1, "a"), Item("z", 2, "a")]);

        Assert.Equal(string.Empty, root.FullPath);
        Assert.Equal(string.Empty, root.Name);
        Assert.False(root.Pinned);
    }

    [Fact]
    public void Empty_input_gives_an_empty_base()
    {
        PathNode<string> root = Build([]);

        Assert.Empty(root.Files);
        Assert.Empty(root.Folders);
        Assert.False(root.Pinned);
    }

    [Fact]
    public void A_folder_with_fewer_than_three_items_is_dissolved_into_its_parent_with_its_path_as_directory()
    {
        PathNode<string> root = Build([Item("a", 0), Item("b1", 1, "sub"), Item("b2", 2, "sub"), Item("c", 3, "x")]);

        Assert.Equal(new[] { "a", "sub/b1", "sub/b2", "x/c" }, Values(root));
        Assert.Empty(root.Folders);
    }

    [Fact]
    public void A_dissolved_folder_keeps_the_path_of_its_whole_subtree_relative_to_the_kept_ancestor()
    {
        PathNode<string> root = Build([Item("s", 0, "a", "b"), Item("t", 1, "a", "b", "c"), Item("u", 2, "a"), Item("v", 3, "a")]);

        PathNode<string> a = Folder(root, "a");
        Assert.Equal(new[] { "b/s", "b/c/t", "u", "v" }, Values(a));
    }

    [Fact]
    public void A_folder_with_three_items_keeps_its_node()
    {
        PathNode<string> root = Build([Item("a", 0), Item("1", 1, "sub"), Item("2", 2, "sub"), Item("3", 3, "sub")]);

        Assert.Equal(new[] { "a" }, Values(root));
        Assert.Equal(new[] { "1", "2", "3" }, Values(Folder(root, "sub")));
    }

    [Fact]
    public void The_count_of_a_folder_includes_the_items_of_its_subtree()
    {
        // "a" has one item of its own and two under "b": three in all, so "a" keeps its node, and "b" with two is dissolved into it.
        PathNode<string> root = Build([Item("own", 0, "a"), Item("p", 1, "a", "b"), Item("q", 2, "a", "b")]);

        PathNode<string> a = Folder(root, "a");
        Assert.Equal(new[] { "own", "b/p", "b/q" }, Values(a));
        Assert.Empty(a.Folders);
    }

    [Fact]
    public void A_chain_of_folders_without_own_items_merges_into_one_node_named_with_slashes()
    {
        PathNode<string> root = Build([Item("1", 0, "src", "Termex"), Item("2", 1, "src", "Termex"), Item("3", 2, "src", "Termex")]);

        PathNode<string> merged = Assert.Single(root.Folders);
        Assert.Equal("src/Termex", merged.Name);
        Assert.Equal("src/Termex", merged.FullPath);
        Assert.Equal(new[] { "1", "2", "3" }, Values(merged));
        Assert.Empty(root.Files);
    }

    [Fact]
    public void A_node_with_own_items_is_not_merged_with_its_child()
    {
        PathNode<string> root = Build([Item("a", 0, "src"), Item("1", 1, "src", "Termex"), Item("2", 2, "src", "Termex"), Item("3", 3, "src", "Termex")]);

        PathNode<string> src = Folder(root, "src");
        Assert.Equal(new[] { "a" }, Values(src));
        Assert.Equal(new[] { "Termex" }, src.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void A_node_whose_only_child_is_dissolved_is_not_merged_and_keeps_the_dissolved_items()
    {
        PathNode<string> root = Build([Item("n1", 0, "n", "s"), Item("n2", 1, "n", "s"), Item("k1", 2, "n", "k"), Item("k2", 3, "n", "k"), Item("k3", 4, "n", "k")]);

        PathNode<string> n = Folder(root, "n");
        Assert.Equal(new[] { "s/n1", "s/n2" }, Values(n));
        Assert.Equal(new[] { "k" }, n.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void Folders_are_ordered_by_the_lowest_order_key_of_the_items_under_them()
    {
        // "x" comes first by name, but "y" has the lower key (1 against 3), so "y" is first.
        PathNode<string> root = Build(
            [Item("x1", 3, "x"), Item("x2", 4, "x"), Item("x3", 5, "x"), Item("y1", 1, "y"), Item("y2", 7, "y"), Item("y3", 8, "y")]);

        Assert.Equal(new[] { "y", "x" }, root.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void Items_are_ordered_by_their_order_key_and_equal_keys_keep_the_given_order()
    {
        PathNode<string> root = Build([Item("c", 2), Item("a", 0), Item("b", 2), Item("d", 1)]);

        Assert.Equal(new[] { "a", "d", "c", "b" }, Values(root));
    }

    [Fact]
    public void Pinned_items_come_first_in_their_node_and_order_keys_are_kept_in_each_part()
    {
        PathNode<string> root = Build([Item("x1", 0), Item("x2", 1), PinnedItem("p2", 2), PinnedItem("p1", 3)]);

        Assert.Equal(new[] { "p2", "p1", "x1", "x2" }, Values(root));
        Assert.Equal(new[] { true, true, false, false }, root.Files.Select(file => file.Value.StartsWith('p')));
    }

    [Fact]
    public void A_pinned_folder_keeps_its_node_and_is_not_merged_with_its_child()
    {
        PathNode<string> root = Build([Item("a", 0, "p", "q"), Item("b", 1, "p", "q"), Item("c", 2, "p", "q")], Folders("p"));

        PathNode<string> p = Assert.Single(root.Folders);
        Assert.Equal("p", p.Name);
        Assert.True(p.Pinned);
        Assert.Empty(p.Files);
        PathNode<string> q = Assert.Single(p.Folders);
        Assert.Equal("q", q.Name);
        Assert.False(q.Pinned);
    }

    [Fact]
    public void A_pinned_folder_with_one_item_keeps_its_node_and_the_item_stays_in_it()
    {
        PathNode<string> root = Build([Item("a", 0, "sub"), Item("b", 1)], Folders("sub"));

        PathNode<string> sub = Folder(root, "sub");
        Assert.True(sub.Pinned);
        Assert.Equal(new[] { "a" }, Values(sub));
        Assert.Equal(new[] { "b" }, Values(root));
    }

    [Fact]
    public void A_folder_with_no_items_that_holds_a_pinned_folder_is_kept_and_not_merged_with_it()
    {
        // "a" has no item under it, so it would be dissolved; it is kept because it holds the pinned "a/p".
        PathNode<string> root = Build([Item("x", 0)], Folders("a", "p"));

        PathNode<string> a = Folder(root, "a");
        Assert.False(a.Pinned);
        Assert.Empty(a.Files);
        PathNode<string> p = Assert.Single(a.Folders);
        Assert.Equal("p", p.Name);
        Assert.True(p.Pinned);
    }

    [Fact]
    public void An_unpinned_chain_above_a_pinned_folder_merges_only_down_to_the_pinned_folders_parent()
    {
        PathNode<string> root = Build([Item("a", 0)], Folders("a", "b", "p"));

        PathNode<string> merged = Assert.Single(root.Folders);
        Assert.Equal("a/b", merged.Name);
        Assert.Equal("a/b", merged.FullPath);
        Assert.False(merged.Pinned);
        PathNode<string> p = Assert.Single(merged.Folders);
        Assert.Equal("p", p.Name);
        Assert.True(p.Pinned);
    }

    [Fact]
    public void An_empty_pinned_folder_gets_a_node_and_is_placed_after_the_pinned_folders_with_items_then_by_path()
    {
        PathNode<string> root = Build(
            [Item("z1", 0, "zz"), Item("z2", 1, "zz"), Item("z3", 2, "zz")],
            Folders("b"),
            Folders("a"),
            Folders("zz"));

        Assert.Equal(new[] { "zz", "a", "b" }, root.Folders.Select(folder => folder.Name));
        Assert.All(root.Folders, folder => Assert.True(folder.Pinned));
        Assert.Empty(Folder(root, "a").Files);
        Assert.Empty(Folder(root, "a").Folders);
    }

    [Fact]
    public void Pinned_folders_come_before_unpinned_ones_even_when_the_unpinned_one_is_more_important()
    {
        PathNode<string> root = Build(
            [Item("u1", 0, "u"), Item("u2", 1, "u"), Item("u3", 2, "u"), Item("p1", 5, "p"), Item("p2", 6, "p"), Item("p3", 7, "p")],
            Folders("p"));

        Assert.Equal(new[] { "p", "u" }, root.Folders.Select(folder => folder.Name));
    }

    [Fact]
    public void Pinning_the_base_marks_the_base_and_adds_no_node()
    {
        PathNode<string> root = Build([Item("a", 0)], []);
        PathNode<string> pinnedRoot = Build([Item("a", 0)], Folders());

        Assert.False(root.Pinned);
        Assert.True(pinnedRoot.Pinned);
        Assert.Empty(pinnedRoot.Folders);
        Assert.Equal(new[] { "a" }, Values(pinnedRoot));
    }

    [Fact]
    public void A_pinned_folder_with_no_items_under_it_is_still_a_node()
    {
        PathNode<string> root = Build([Item("a", 0)], Folders("gone"));

        PathNode<string> gone = Assert.Single(root.Folders);
        Assert.Equal("gone", gone.Name);
        Assert.Equal("gone", gone.FullPath);
        Assert.True(gone.Pinned);
        Assert.Empty(gone.Files);
        Assert.Empty(gone.Folders);
    }

    [Fact]
    public void An_empty_name_is_joined_with_the_next_name_so_a_root_step_gives_a_leading_slash()
    {
        PathNode<string> root = Build([Item("x1", 0, "", "srv"), Item("x2", 1, "", "srv"), Item("x3", 2, "", "srv")]);

        PathNode<string> srv = Assert.Single(root.Folders);
        Assert.Equal("/srv", srv.Name);
        Assert.Equal("/srv", srv.FullPath);
        Assert.Equal(new[] { "x1", "x2", "x3" }, Values(srv));
    }

    [Fact]
    public void Items_in_their_own_node_have_an_empty_directory_and_keep_their_values()
    {
        PathNode<string> root = Build([Item("a", 0), Item("1", 1, "d"), Item("2", 2, "d"), Item("3", 3, "d")]);

        Assert.All(root.Files, file => Assert.Equal(string.Empty, file.Directory));
        Assert.Equal("a", root.Files.Single().Value);
        Assert.All(Folder(root, "d").Files, file => Assert.Equal(string.Empty, file.Directory));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => PathTree.Build<string>(null!, []));
        Assert.Throws<ArgumentNullException>(() => PathTree.Build<string>([], null!));
    }
}
