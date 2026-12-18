using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>The grouping of items into runs under their folders, in one pass and without changing their order. Paths are plain strings.</summary>
public class PathRunsTests
{
    private static PathItem<string> Item(string value, params string[] folders) => new(value, Folders(folders), 0, Pinned: false);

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

    // The result as text: an item is its directory and value, and a group is its name, its ordinal and its entries in brackets.
    private static string Render(IEnumerable<PathRunEntry<string>> entries) => string.Join(" ", entries.Select(RenderEntry));

    private static string RenderEntry(PathRunEntry<string> entry) => entry switch
    {
        PathRunItem<string> item => item.Directory + item.Value,
        PathRunGroup<string> group => $"{group.Name}#{group.Ordinal}[{Render(group.Entries)}]",
        _ => throw new InvalidOperationException("An unknown entry."),
    };

    private static string Run(params PathItem<string>[] items) => Render(PathRuns.Build(items));

    [Fact]
    public void Items_keep_their_order_and_the_items_without_steps_are_the_base()
    {
        Assert.Equal("top 1 2", Run(Item("top"), Item("1"), Item("2")));
    }

    [Fact]
    public void Empty_input_gives_an_empty_result()
    {
        Assert.Empty(PathRuns.Build(new List<PathItem<string>>()));
    }

    [Fact]
    public void A_folder_with_three_items_is_a_group_in_which_the_items_are_in_their_own_folder()
    {
        Assert.Equal("a#0[1 2 3]", Run(Item("1", "a"), Item("2", "a"), Item("3", "a")));
    }

    [Fact]
    public void A_folder_with_fewer_than_three_items_is_dissolved_into_the_base_with_its_name_before_the_directory()
    {
        Assert.Equal("a/1 a/2", Run(Item("1", "a"), Item("2", "a")));
    }

    [Fact]
    public void The_example_keeps_the_order_of_the_scores_and_gives_the_groups_where_their_first_item_is()
    {
        // The items as the find shows them, best first: src/a/1 2 3, then src/b/4, docs/5, and src/a/6 again.
        string result = Run(
            Item("1", "src", "a"),
            Item("2", "src", "a"),
            Item("3", "src", "a"),
            Item("4", "src", "b"),
            Item("5", "docs"),
            Item("6", "src", "a"));

        Assert.Equal("src#0[a#0[1 2 3] b/4] docs/5 src/a/6", result);
    }

    [Fact]
    public void A_folder_is_interrupted_by_another_folder_and_its_run_after_it_is_a_group_of_its_own()
    {
        // The second run of src is one item, so it is shown in the base, with its folders.
        string result = Run(Item("1", "src"), Item("2", "src"), Item("3", "src"), Item("4", "docs"), Item("5", "src"));

        Assert.Equal("src#0[1 2 3] docs/4 src/5", result);
    }

    [Fact]
    public void Groups_nest_under_their_folders_and_the_items_of_the_outer_folder_keep_their_place_around_them()
    {
        string result = Run(
            Item("1", "a"),
            Item("2", "a"),
            Item("3", "a"),
            Item("4", "a", "b"),
            Item("5", "a", "b"),
            Item("6", "a", "b"));

        Assert.Equal("a#0[1 2 3 b#0[4 5 6]]", result);
    }

    [Fact]
    public void A_group_whose_only_entry_is_a_group_merges_with_it_into_one_group_named_with_slashes()
    {
        Assert.Equal("a/b#0[1 2 3]", Run(Item("1", "a", "b"), Item("2", "a", "b"), Item("3", "a", "b")));
        Assert.Equal("a/b/c#0[1 2 3]", Run(Item("1", "a", "b", "c"), Item("2", "a", "b", "c"), Item("3", "a", "b", "c")));
    }

    [Fact]
    public void A_group_with_its_own_items_and_a_group_is_not_merged()
    {
        Assert.Equal("a#0[1 b#0[2 3 4]]", Run(Item("1", "a"), Item("2", "a", "b"), Item("3", "a", "b"), Item("4", "a", "b")));
    }

    [Fact]
    public void Dissolving_moves_an_item_up_through_several_levels_with_each_name_before_its_directory()
    {
        // a has three items once b and c are dissolved: b/c/1 is moved up through b and c into a.
        Assert.Equal("a#0[b/c/1 3 4]", Run(Item("1", "a", "b", "c"), Item("3", "a"), Item("4", "a")));
    }

    [Fact]
    public void Dissolving_a_folder_that_holds_a_small_folder_keeps_the_whole_path_below_the_kept_folder()
    {
        Assert.Equal("a#0[b/c/1 b/c/2 3]", Run(Item("1", "a", "b", "c"), Item("2", "a", "b", "c"), Item("3", "a")));
    }

    [Fact]
    public void Several_groups_of_one_folder_are_numbered_in_their_order()
    {
        string result = Run(
            Item("1", "a"),
            Item("2", "a"),
            Item("3", "a"),
            Item("4", "b"),
            Item("5", "a"),
            Item("6", "a"),
            Item("7", "a"));

        Assert.Equal("a#0[1 2 3] b/4 a#1[5 6 7]", result);
    }

    [Fact]
    public void Two_groups_inside_one_folder_are_both_kept_in_their_order_and_the_folder_is_not_merged_with_them()
    {
        // x and y are groups of their own below a, so a holds both and is a group with two entries: it is not merged with either.
        string result = Run(
            Item("1", "a", "x"),
            Item("2", "a", "x"),
            Item("3", "a", "x"),
            Item("4", "a", "y"),
            Item("5", "a", "y"),
            Item("6", "a", "y"));

        Assert.Equal("a#0[x#0[1 2 3] y#0[4 5 6]]", result);
    }

    [Fact]
    public void Groups_of_the_root_step_and_a_home_step_take_the_names_of_their_steps()
    {
        // The root is an empty name: joined with the next name it gives the leading slash of the path.
        var root = new PathItem<string>[]
        {
            new("1", [new PathStep(string.Empty, "/"), new PathStep("tmp", "/tmp")], 0, false),
            new("2", [new PathStep(string.Empty, "/"), new PathStep("tmp", "/tmp")], 1, false),
            new("3", [new PathStep(string.Empty, "/"), new PathStep("tmp", "/tmp")], 2, false),
        };
        Assert.Equal("/tmp#0[1 2 3]", Render(PathRuns.Build(root)));

        var rootSmall = new PathItem<string>[]
        {
            new("1", [new PathStep(string.Empty, "/"), new PathStep("tmp", "/tmp")], 0, false),
            new("2", [new PathStep(string.Empty, "/"), new PathStep("tmp", "/tmp")], 1, false),
        };
        Assert.Equal("/tmp/1 /tmp/2", Render(PathRuns.Build(rootSmall)));

        var home = new PathItem<string>[]
        {
            new("1", [new PathStep("~", "/home/u"), new PathStep("docs", "/home/u/docs")], 0, false),
            new("2", [new PathStep("~", "/home/u"), new PathStep("docs", "/home/u/docs")], 1, false),
            new("3", [new PathStep("~", "/home/u"), new PathStep("docs", "/home/u/docs")], 2, false),
        };
        Assert.Equal("~/docs#0[1 2 3]", Render(PathRuns.Build(home)));
    }

    [Fact]
    public void Each_group_is_given_the_full_path_of_its_folder()
    {
        IReadOnlyList<PathRunEntry<string>> result = PathRuns.Build(new[]
        {
            Item("1", "a", "b"), Item("2", "a", "b"), Item("3", "a", "b"),
        });

        PathRunGroup<string> group = Assert.IsType<PathRunGroup<string>>(Assert.Single(result));
        Assert.Equal("a/b", group.FullPath);
        Assert.Equal("a/b", group.Name);
    }

    [Fact]
    public void A_folder_of_fewer_than_three_items_in_the_base_is_one_item_with_its_directory_from_the_base()
    {
        IReadOnlyList<PathRunEntry<string>> result = PathRuns.Build(new[] { Item("1", "a", "b") });

        PathRunItem<string> item = Assert.IsType<PathRunItem<string>>(Assert.Single(result));
        Assert.Equal("a/b/", item.Directory);
        Assert.Equal("1", item.Value);
    }

    [Fact]
    public void Items_with_their_order_keys_are_not_reordered_by_the_grouping()
    {
        // The order of the items is the order they are given, whatever their keys.
        var items = new PathItem<string>[]
        {
            new("1", Folders("a"), 9, false),
            new("2", Folders("a"), 0, true),
            new("3", Folders("a"), 4, false),
        };

        Assert.Equal("a#0[1 2 3]", Render(PathRuns.Build(items)));
    }

    [Fact]
    public void Random_items_keep_their_order_and_every_group_has_three_or_more_consecutive_items_below_its_folder()
    {
        var random = new Random(20260618);
        string[] names = ["a", "b", "c"];
        for (int round = 0; round < 300; round++)
        {
            int count = random.Next(0, 30);
            var items = new List<PathItem<string>>();
            for (int i = 0; i < count; i++)
            {
                int depth = random.Next(0, 4);
                string[] folders = Enumerable.Range(0, depth).Select(_ => names[random.Next(names.Length)]).ToArray();
                string value = string.Join('/', folders.Append(i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                items.Add(new PathItem<string>(value, Folders(folders), i, Pinned: false));
            }

            var flat = new List<string>();
            var groups = new List<(string FullPath, List<int> Positions)>();
            Flatten(PathRuns.Build(items), flat, groups);

            Assert.Equal(items.Select(item => item.Value), flat);
            foreach ((string fullPath, List<int> positions) in groups)
            {
                Assert.True(positions.Count >= 3, $"A group of {positions.Count} items in round {round}.");
                Assert.Equal(positions[0] + positions.Count - 1, positions[^1]);
                Assert.All(positions, position => Assert.StartsWith(fullPath + "/", flat[position], StringComparison.Ordinal));
            }
        }
    }

    // Flattens the result into the values in order, and records for each group the positions of its items in that order.
    private static void Flatten(IEnumerable<PathRunEntry<string>> entries, List<string> flat, List<(string FullPath, List<int> Positions)> groups)
    {
        foreach (PathRunEntry<string> entry in entries)
        {
            if (entry is PathRunItem<string> item)
            {
                flat.Add(item.Value);
                continue;
            }

            var group = (PathRunGroup<string>)entry;
            var positions = new List<int>();
            int start = flat.Count;
            Flatten(group.Entries, flat, groups);
            for (int position = start; position < flat.Count; position++)
            {
                positions.Add(position);
            }

            groups.Add((group.FullPath, positions));
        }
    }
}
