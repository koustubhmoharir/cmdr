using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>The browser's sort order: folders first in both directions, nulls lowest, and ties broken by name.</summary>
public class FolderSortTests
{
    [Fact]
    public void FoldersComeFirst_InBothDirections_ByName()
    {
        FolderEntry[] entries = [File("b.txt"), Folder("a"), File("c.txt")];

        Assert.Equal(["a", "b.txt", "c.txt"], Names(FolderSort.Sort(entries, FolderSortColumn.Name, ascending: true)));
        Assert.Equal(["a", "c.txt", "b.txt"], Names(FolderSort.Sort(entries, FolderSortColumn.Name, ascending: false)));
    }

    [Fact]
    public void FoldersComeFirst_WhenSortingBySize_InBothDirections()
    {
        FolderEntry[] entries = [File("big", 900), Folder("zeta"), File("small", 1), Folder("alpha")];

        Assert.Equal(["alpha", "zeta", "small", "big"], Names(FolderSort.Sort(entries, FolderSortColumn.Size, ascending: true)));
        Assert.Equal(["alpha", "zeta", "big", "small"], Names(FolderSort.Sort(entries, FolderSortColumn.Size, ascending: false)));
    }

    [Fact]
    public void NullSize_IsLowerThanAnySize()
    {
        FolderEntry[] entries = [File("five", 5), File("unknown"), File("one", 1)];

        Assert.Equal(["unknown", "one", "five"], Names(FolderSort.Sort(entries, FolderSortColumn.Size, ascending: true)));
        Assert.Equal(["five", "one", "unknown"], Names(FolderSort.Sort(entries, FolderSortColumn.Size, ascending: false)));
    }

    [Fact]
    public void NullModified_IsLowerThanAnyTime()
    {
        FolderEntry[] entries =
        [
            File("middle", modified: new DateTime(2021, 6, 1)),
            File("unknown"),
            File("early", modified: new DateTime(2019, 1, 1)),
        ];

        Assert.Equal(["unknown", "early", "middle"], Names(FolderSort.Sort(entries, FolderSortColumn.Modified, ascending: true)));
        Assert.Equal(["middle", "early", "unknown"], Names(FolderSort.Sort(entries, FolderSortColumn.Modified, ascending: false)));
    }

    [Fact]
    public void Type_OrdersByExtension_WithNoExtensionFirst()
    {
        FolderEntry[] entries = [File("x.txt"), File("noext"), File("y.abc")];

        Assert.Equal(["noext", "y.abc", "x.txt"], Names(FolderSort.Sort(entries, FolderSortColumn.Type, ascending: true)));
        Assert.Equal(["x.txt", "y.abc", "noext"], Names(FolderSort.Sort(entries, FolderSortColumn.Type, ascending: false)));
    }

    [Fact]
    public void TiesOnSize_AreOrderedByNameAscending_InBothDirections()
    {
        FolderEntry[] entries = [File("b", 7), File("a", 7), File("c", 9)];

        Assert.Equal(["a", "b", "c"], Names(FolderSort.Sort(entries, FolderSortColumn.Size, ascending: true)));
        Assert.Equal(["c", "a", "b"], Names(FolderSort.Sort(entries, FolderSortColumn.Size, ascending: false)));
    }

    [Fact]
    public void SameName_InDifferentFolders_IsStableInBothDirections_ByFullPath()
    {
        // Search results can repeat a name, so the full path decides the order among them.
        FolderEntry second = File("same.txt", 3, dir: "/root/two");
        FolderEntry first = File("same.txt", 3, dir: "/root/one");

        FolderEntry[] ascending = FolderSort.Sort([second, first], FolderSortColumn.Size, ascending: true);
        FolderEntry[] descending = FolderSort.Sort([second, first], FolderSortColumn.Size, ascending: false);

        Assert.Equal(first.FullPath, ascending[0].FullPath);
        Assert.Equal(second.FullPath, ascending[1].FullPath);
        Assert.Equal(first.FullPath, descending[0].FullPath);
        Assert.Equal(second.FullPath, descending[1].FullPath);
    }

    [Fact]
    public void Sort_ReturnsANewArray_AndLeavesTheInputAlone()
    {
        FolderEntry[] entries = [File("b"), File("a")];

        FolderEntry[] sorted = FolderSort.Sort(entries, FolderSortColumn.Name, ascending: true);

        Assert.NotSame(entries, sorted);
        Assert.Equal(["b", "a"], Names(entries));
    }

    private static FolderEntry Folder(string name) => new(name, Path.Join("/root", name), true, false, null, null);

    private static FolderEntry File(string name, long? size = null, DateTime? modified = null, string dir = "/root") =>
        new(name, Path.Join(dir, name), false, false, size, modified);

    private static string[] Names(IEnumerable<FolderEntry> entries) => entries.Select(e => e.Name).ToArray();
}
