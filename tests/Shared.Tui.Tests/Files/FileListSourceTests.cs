using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;

namespace Shared.Tui.Tests.Files;

/// <summary>A folder tree held in memory, as an archive is: its entries have full paths below the root, and nothing is read from the disk.</summary>
internal sealed class MemorySource : FileListSource
{
    private readonly Dictionary<string, List<FolderEntry>> _children = new(StringComparer.Ordinal);
    private readonly List<FolderEntry> _all = [];

    /// <summary>Creates the tree. Each path is a full path below the root, and a parent folder is made when it is not given.</summary>
    /// <param name="root">The full path of the top folder. It does not exist on the disk.</param>
    /// <param name="paths">The folders and files, as (path, is a folder).</param>
    public MemorySource(string root, params (string Path, bool IsFolder)[] paths)
        : base(root)
    {
        _children[root] = [];
        foreach ((string path, bool isFolder) in paths)
        {
            Add(path, isFolder);
        }

        Search = new MemoryCandidates(this);
    }

    /// <inheritdoc/>
    public override IFileCandidateSource Search { get; }

    /// <inheritdoc/>
    public override FolderContents Read(string folder, CancellationToken cancellation) =>
        _children.TryGetValue(folder, out List<FolderEntry>? list)
            ? new FolderContents(folder, list, null)
            : new FolderContents(folder, [], $"{folder} is not a folder.");

    /// <inheritdoc/>
    public override bool Exists(string folder) => _children.ContainsKey(folder);

    internal IEnumerable<FolderEntry> EntriesBelow(string folder) =>
        _all.Where(entry => entry.FullPath.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    private void Add(string path, bool isFolder)
    {
        string parent = Path.GetDirectoryName(path)!;
        if (!_children.ContainsKey(parent))
        {
            Add(parent, isFolder: true);
        }

        var entry = new FolderEntry(Path.GetFileName(path), path, isFolder, false, isFolder ? null : 10, DateTime.Now);
        _children[parent].Add(entry);
        _all.Add(entry);
        if (isFolder)
        {
            _children[path] = [];
        }
    }

    // The candidates of a search: every entry below the searched folder, in the tree.
    private sealed class MemoryCandidates(MemorySource source) : IFileCandidateSource
    {
        public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation) =>
            source.EntriesBelow(folder);
    }
}

/// <summary>A source of a list: the list starts at the source's root, stays within it, and reads the source's entries, never the disk.</summary>
[Collection("Terminal GUI")]
public sealed class FileListSourceTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "no-such-archive-" + Guid.NewGuid().ToString("N") + ".zip");

    private static string Under(params string[] parts) => Path.Combine([Root, .. parts]);

    [Fact]
    public void Opening_the_root_lists_the_source_entries_and_the_disk_is_not_read()
    {
        var source = new MemorySource(Root, (Under("docs"), true), (Under("docs", "a.txt"), false), (Under("zeta.txt"), false));
        using IApplication app = Host.Start(80, 12);
        FileListView view = new(app, source) { UseNerdIcons = false };

        Host.Run(app, 80, 12, [view], () => view.Open(Root));

        Assert.Equal(Root, view.Folder);
        Assert.Equal(["docs", "zeta.txt"], view.Entries.Select(e => e.Name));
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public void Up_and_Back_never_leave_the_root()
    {
        var source = new MemorySource(Root, (Under("docs"), true), (Under("docs", "a.txt"), false));
        using IApplication app = Host.Start(80, 12);
        FileListView view = new(app, source) { UseNerdIcons = false };

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(Root),
            () => view.Open(Under("docs")),
            () => view.Back(),
            () => Assert.Equal(Root, view.Folder),
            () => view.Up(),
            () => Assert.Equal(Root, view.Folder));
    }

    [Fact]
    public void A_folder_the_source_does_not_have_shows_the_nearest_one_above_it_and_says_so()
    {
        var source = new MemorySource(Root, (Under("docs"), true), (Under("docs", "a.txt"), false));
        using IApplication app = Host.Start(80, 12);
        string? notice = null;
        FileListView view = new(app, source) { UseNerdIcons = false };
        view.Notice += message => notice = message;

        Host.Run(app, 80, 12, [view], () => view.Open(Under("docs", "missing", "deeper")));

        Assert.Equal(Under("docs"), view.Folder);
        Assert.Equal(["a.txt"], view.Entries.Select(e => e.Name));
        Assert.NotNull(notice);
    }

    [Fact]
    public void A_name_search_of_a_source_keeps_the_size_and_time_of_its_entries_and_never_reads_the_disk()
    {
        var source = new MemorySource(Root, (Under("docs"), true), (Under("docs", "alpha.txt"), false));
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);

        // The internal constructor takes the source; the search is posted to the queue, which the steps drain.
        FileListView view = new(app, null, null, null, queue.Post, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(1), null, null, TimeSpan.Zero, null, source)
        {
            UseNerdIcons = false,
        };

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(Root),
            () => view.Search("alp"),
            () => queue.DrainUntil(() => view.Entries.Count == 1));

        FolderEntry found = Assert.Single(view.Entries);
        Assert.Equal("alpha.txt", found.Name);
        Assert.Equal(10, found.Size);
        Assert.NotNull(found.Modified);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public void The_search_of_a_source_walks_its_entries_and_never_the_disk()
    {
        var source = new MemorySource(Root, (Under("docs"), true), (Under("docs", "alpha.txt"), false), (Under("beta.txt"), false));

        string[] names = source.Search
            .Candidates(Root, FuzzyQuery.Parse("alp"), [], CancellationToken.None)
            .Select(entry => entry.Name)
            .Order()
            .ToArray();

        Assert.Equal(["alpha.txt", "beta.txt", "docs"], names);
        Assert.False(Directory.Exists(Root));
    }
}
