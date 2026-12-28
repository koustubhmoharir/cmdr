using System.Text.Json;
using Shared.Core;

namespace Shared.Core.Tests.Config;

public class RecentFilesTests
{
    [Fact]
    public void Load_MissingStore_ReturnsEmpty()
    {
        using var dir = new TempDir();

        RecentFiles recent = RecentFiles.Load(dir.File("missing.json"));

        Assert.Empty(recent.Files);
        Assert.Equal(dir.File("missing.json"), recent.StorePath);
    }

    [Fact]
    public void Load_MalformedJson_ReturnsEmpty()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        File.WriteAllText(path, "{ \"files\": [ \"/a\"");

        Assert.Empty(RecentFiles.Load(path).Files);
    }

    [Fact]
    public void Load_JsonNull_ReturnsEmpty()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        File.WriteAllText(path, "null");

        Assert.Empty(RecentFiles.Load(path).Files);
    }

    [Fact]
    public void Load_FilesNull_ReturnsEmpty()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        File.WriteAllText(path, "{ \"files\": null }");

        Assert.Empty(RecentFiles.Load(path).Files);
    }

    [Fact]
    public void Load_DropsNullBlankAndRelativeEntries()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        string keep = dir.File("keep.json");
        File.WriteAllText(path, "{ \"files\": [null, \"\", \"   \", \"relative/a.json\", " + Quote(keep) + "] }");

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(new[] { keep }, recent.Files);
    }

    [Fact]
    public void Load_DropsDuplicatesKeepingFirst()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        string a = dir.File("a.json");
        string b = dir.File("b.json");
        File.WriteAllText(path, "{ \"files\": [" + Quote(a) + ", " + Quote(b) + ", " + Quote(a) + "] }");

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(new[] { a, b }, recent.Files);
    }

    [Fact]
    public void Load_BomNormalizesAndDeduplicatesPathsAndDropsInvalidPath()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        string valid = dir.File("a.json");
        string alias = Path.Combine(dir.Path, "sub", "..", "a.json");
        string json = JsonSerializer.Serialize(new { files = new[] { valid, alias, dir.Path + "\0bad" } });
        File.WriteAllBytes(path, [.. new System.Text.UTF8Encoding(true).GetPreamble(), .. System.Text.Encoding.UTF8.GetBytes(json)]);

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(new[] { valid }, recent.Files);
        Assert.True(recent.Remove(alias));
        Assert.Empty(recent.Files);
    }

    [Fact]
    public void MaxEntries_IsOneHundred()
    {
        Assert.Equal(100, RecentFiles.MaxEntries);
    }

    [Fact]
    public void Load_TruncatesToMaxEntries()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        var entries = Enumerable.Range(0, RecentFiles.MaxEntries + 5).Select(i => dir.File($"f{i}.json")).ToList();
        File.WriteAllText(path, JsonSerializer.Serialize(new { files = entries }));

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(RecentFiles.MaxEntries, recent.Files.Count);
        Assert.Equal(entries.Take(RecentFiles.MaxEntries), recent.Files);
    }

    [Fact]
    public void Add_PutsNewestFirst()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));

        recent.Add(dir.File("a.json"));
        recent.Add(dir.File("b.json"));

        Assert.Equal(new[] { dir.File("b.json"), dir.File("a.json") }, recent.Files);
    }

    [Fact]
    public void Add_ExistingPath_MovesToFrontWithoutDuplicating()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("a.json"));
        recent.Add(dir.File("b.json"));
        recent.Add(dir.File("c.json"));

        recent.Add(dir.File("a.json"));

        Assert.Equal(new[] { dir.File("a.json"), dir.File("c.json"), dir.File("b.json") }, recent.Files);
    }

    [Fact]
    public void Add_RelativePath_StoresFullPath()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));

        recent.Add(Path.Combine("relative", "x.json"));

        Assert.Equal(Path.GetFullPath(Path.Combine("relative", "x.json")), Assert.Single(recent.Files));
    }

    [Fact]
    public void Add_BeyondMaxEntries_DropsOldest()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        for (int i = 0; i <= RecentFiles.MaxEntries; i++)
        {
            recent.Add(dir.File($"f{i}.json"));
        }

        Assert.Equal(RecentFiles.MaxEntries, recent.Files.Count);
        Assert.Equal(dir.File($"f{RecentFiles.MaxEntries}.json"), recent.Files[0]);
        Assert.DoesNotContain(dir.File("f0.json"), recent.Files);
    }

    [Fact]
    public void Add_DifferentCaseOfSamePath_DedupesOnlyOnCaseInsensitiveOs()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));

        recent.Add(dir.File("A.json"));
        recent.Add(dir.File("a.json"));

        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Assert.Equal(new[] { dir.File("a.json") }, recent.Files);
        }
        else
        {
            Assert.Equal(new[] { dir.File("a.json"), dir.File("A.json") }, recent.Files);
        }
    }

    [Fact]
    public void Remove_ReturnsTrueWhenPresentAndFalseWhenNot()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("a.json"));

        Assert.True(recent.Remove(dir.File("a.json")));
        Assert.Empty(recent.Files);
        Assert.False(recent.Remove(dir.File("a.json")));
    }

    [Fact]
    public void TrySave_ThenLoad_RoundTripsOrder()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        var recent = RecentFiles.Load(path);
        recent.Add(dir.File("a.json"));
        recent.Add(dir.File("b.json"));
        recent.Add(dir.File("c.json"));

        Assert.True(recent.TrySave());

        byte[] bytes = File.ReadAllBytes(path);
        Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }), "File must not have a BOM.");
        Assert.Equal((byte)'\n', bytes[^1]);

        RecentFiles reloaded = RecentFiles.Load(path);
        Assert.Equal(new[] { dir.File("c.json"), dir.File("b.json"), dir.File("a.json") }, reloaded.Files);
    }

    [Fact]
    public void TrySave_CreatesMissingDirectory()
    {
        using var dir = new TempDir();
        string path = dir.File(Path.Combine("nested", "app", "recent.json"));
        var recent = RecentFiles.Load(path);
        recent.Add(dir.File("a.json"));

        Assert.True(recent.TrySave());

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void TrySave_LeavesNoTempFiles()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("a.json"));

        Assert.True(recent.TrySave());
        Assert.True(recent.TrySave());

        Assert.DoesNotContain(Directory.EnumerateFiles(dir.Path, "*", SearchOption.AllDirectories), f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public void TrySave_KeepsExistingOwnerOnlyMode()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        string path = dir.File("recent.json");
        var recent = RecentFiles.Load(path);
        recent.Add(dir.File("a.json"));
        Assert.True(recent.TrySave());
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        recent.Add(dir.File("b.json"));

        Assert.True(recent.TrySave());

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(new[] { dir.File("b.json"), dir.File("a.json") }, RecentFiles.Load(path).Files);
    }

    [Fact]
    public void TrySave_ThroughSymlink_UpdatesTargetAndKeepsLink()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        string target = dir.File("recent-target.json");
        string link = dir.File("recent.json");
        Assert.True(RecentFiles.Load(target).TrySave());
        File.CreateSymbolicLink(link, "recent-target.json");
        var recent = RecentFiles.Load(link);
        recent.Add(dir.File("a.json"));

        Assert.True(recent.TrySave());

        Assert.Equal("recent-target.json", new FileInfo(link).LinkTarget);
        Assert.Equal(new[] { dir.File("a.json") }, RecentFiles.Load(target).Files);
        Assert.Equal(new[] { dir.File("a.json") }, RecentFiles.Load(link).Files);
    }

    [Fact]
    public void TrySave_ReturnsFalse_WhenDirectoryCannotBeCreated()
    {
        using var dir = new TempDir();
        // A regular file where the store's directory should be.
        File.WriteAllText(dir.File("blocker"), "not a directory");
        var recent = RecentFiles.Load(dir.File(Path.Combine("blocker", "recent.json")));
        recent.Add(dir.File("a.json"));

        Assert.False(recent.TrySave());
    }

    [Fact]
    public void DefaultStorePathFor_EndsWithAppFolderAndRecentJson_WhenKnown()
    {
        string? path = RecentFiles.DefaultStorePathFor("shared-test-app");

        if (path is not null)
        {
            Assert.EndsWith(Path.Combine("shared-test-app", "recent.json"), path);
        }
    }

    [Fact]
    public void DefaultStorePathFor_EmptyAppName_Throws()
    {
        Assert.Throws<ArgumentException>(() => RecentFiles.DefaultStorePathFor(string.Empty));
    }

    // A JSON string literal for a path, so that paths with backslashes (Windows) are escaped.
    [Fact]
    public void Pin_and_Unpin_return_whether_anything_changed()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));

        Assert.True(recent.Pin(dir.Path));
        Assert.False(recent.Pin(dir.Path));
        Assert.True(recent.IsPinned(dir.Path));
        Assert.True(recent.Unpin(dir.Path));
        Assert.False(recent.Unpin(dir.Path));
        Assert.False(recent.IsPinned(dir.Path));
    }

    [Fact]
    public void Pinned_paths_are_normalized_like_files()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));

        Assert.True(recent.Pin(Path.Combine(dir.Path, "sub", "..", "a.json")));
        Assert.False(recent.Pin(dir.File("a.json")));
        Assert.True(recent.IsPinned(dir.File("a.json")));
        Assert.True(recent.Pin(dir.Path + Path.DirectorySeparatorChar));
        Assert.True(recent.IsPinned(dir.Path));
        Assert.Equal(2, recent.Pinned.Count);
    }

    [Fact]
    public void Pins_are_saved_and_loaded_with_the_files()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        var recent = RecentFiles.Load(path);
        recent.Add(dir.File("a.json"));
        recent.Pin(dir.File("a.json"));
        recent.Pin(dir.File("folder"));

        Assert.True(recent.TrySave());

        RecentFiles reloaded = RecentFiles.Load(path);
        Assert.Equal(new[] { dir.File("a.json") }, reloaded.Files);
        Assert.True(reloaded.IsPinned(dir.File("a.json")));
        Assert.True(reloaded.IsPinned(dir.File("folder")));
        Assert.Equal(2, reloaded.Pinned.Count);
    }

    [Fact]
    public void A_store_without_pins_loads_with_none()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        File.WriteAllText(path, "{ \"files\": [" + Quote(dir.File("a.json")) + "] }");

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(new[] { dir.File("a.json") }, recent.Files);
        Assert.Empty(recent.Pinned);
    }

    [Fact]
    public void Load_normalizes_pinned_paths_and_drops_invalid_ones()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        string alias = Path.Combine(dir.Path, "sub", "..", "folder") + Path.DirectorySeparatorChar;
        File.WriteAllText(path, "{ \"pinned\": [null, \"\", \"relative/x\", " + Quote(alias) + ", " + Quote(dir.File("folder")) + "] }");

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(new[] { dir.File("folder") }, recent.Pinned);
    }

    [Fact]
    public void A_pinned_file_is_kept_when_more_than_MaxEntries_unpinned_files_are_added_after_it()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("keep.json"));
        recent.Pin(dir.File("keep.json"));

        for (int i = 0; i < RecentFiles.MaxEntries + 5; i++)
        {
            recent.Add(dir.File($"f{i}.json"));
        }

        Assert.Equal(RecentFiles.MaxEntries + 1, recent.Files.Count);
        Assert.Equal(dir.File("keep.json"), recent.Files[^1]);
        Assert.Equal(dir.File($"f{RecentFiles.MaxEntries + 4}.json"), recent.Files[0]);
    }

    [Fact]
    public void Load_keeps_a_pinned_file_beyond_the_limit_and_truncates_only_the_unpinned_ones()
    {
        using var dir = new TempDir();
        string path = dir.File("recent.json");
        var entries = Enumerable.Range(0, RecentFiles.MaxEntries + 20).Select(i => dir.File($"f{i}.json")).ToList();
        string pinned = entries[RecentFiles.MaxEntries + 10];
        File.WriteAllText(path, JsonSerializer.Serialize(new { files = entries, pinned = new[] { pinned } }));

        RecentFiles recent = RecentFiles.Load(path);

        Assert.Equal(RecentFiles.MaxEntries + 1, recent.Files.Count);
        Assert.Contains(pinned, recent.Files);
        Assert.Equal(entries.Take(RecentFiles.MaxEntries), recent.Files.Where(file => file != pinned));
    }

    [Fact]
    public void Remove_also_unpins_the_path()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("a.json"));
        recent.Pin(dir.File("a.json"));

        Assert.True(recent.Remove(dir.File("a.json")));

        Assert.False(recent.IsPinned(dir.File("a.json")));
        Assert.Empty(recent.Pinned);
    }

    [Fact]
    public void RemoveUnder_removes_the_entries_and_pins_equal_to_or_below_the_folder_and_no_other_path()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("sub/a.json"));
        recent.Add(dir.File("other.json"));
        recent.Add(dir.File("subway.json"));
        recent.Add(dir.File("sub/deep/b.json"));
        recent.Pin(dir.File("sub"));

        Assert.True(recent.RemoveUnder(dir.File("sub")));

        Assert.Equal(new[] { dir.File("subway.json"), dir.File("other.json") }, recent.Files);
        Assert.Empty(recent.Pinned);
        Assert.False(recent.RemoveUnder(dir.File("sub")));
    }

    [Fact]
    public void Replace_moves_the_entries_and_pins_below_the_old_path_to_the_new_one_in_their_places()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("a/y.json"));
        recent.Add(dir.File("ab.json"));
        recent.Add(dir.File("a/x.json"));
        recent.Pin(dir.File("a"));

        Assert.True(recent.Replace(dir.File("a"), dir.File("c")));

        Assert.Equal(new[] { dir.File("c/x.json"), dir.File("ab.json"), dir.File("c/y.json") }, recent.Files);
        Assert.True(recent.IsPinned(dir.File("c")));
        Assert.False(recent.IsPinned(dir.File("a")));
    }

    [Fact]
    public void Replace_lets_a_moved_entry_take_the_place_of_an_entry_already_at_the_new_path_and_keeps_either_pin()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("new.json"));
        recent.Add(dir.File("old.json"));
        recent.Pin(dir.File("old.json"));

        Assert.True(recent.Replace(dir.File("old.json"), dir.File("new.json")));

        Assert.Equal(new[] { dir.File("new.json") }, recent.Files);
        Assert.True(recent.IsPinned(dir.File("new.json")));
        Assert.False(recent.IsPinned(dir.File("old.json")));
    }

    [Fact]
    public void Replace_returns_false_and_changes_nothing_when_no_entry_or_pin_is_at_or_below_the_old_path()
    {
        using var dir = new TempDir();
        var recent = RecentFiles.Load(dir.File("recent.json"));
        recent.Add(dir.File("a.json"));

        Assert.False(recent.Replace(dir.File("missing.json"), dir.File("new.json")));

        Assert.Equal(new[] { dir.File("a.json") }, recent.Files);
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value);

    [Fact]
    public void TrySave_KeepsWhatAnotherInstanceSavedAndHoldsTheMergedList()
    {
        using var dir = new TempDir();
        string store = dir.File("recent.json");
        string one = dir.File("one"), two = dir.File("two"), three = dir.File("three"), four = dir.File("four");
        RecentFiles start = RecentFiles.Load(store);
        start.Add(two);
        start.Add(one);
        start.Pin(two);
        Assert.True(start.TrySave());

        RecentFiles first = RecentFiles.Load(store);
        RecentFiles second = RecentFiles.Load(store);
        first.Add(three);
        first.Pin(three);
        Assert.True(first.TrySave());
        second.Remove(one);
        second.Unpin(two);
        second.Add(four);
        Assert.True(second.TrySave());

        Assert.Equal([four, three, two], second.Files);
        Assert.Equal([three], second.Pinned);
        RecentFiles stored = RecentFiles.Load(store);
        Assert.Equal([four, three, two], stored.Files);
        Assert.Equal([three], stored.Pinned);
    }

    [Fact]
    public void TrySave_DoesNotRepeatAnAlreadySavedChange()
    {
        using var dir = new TempDir();
        string store = dir.File("recent.json");
        RecentFiles first = RecentFiles.Load(store);
        first.Add(dir.File("one"));
        Assert.True(first.TrySave());
        RecentFiles second = RecentFiles.Load(store);
        second.Remove(dir.File("one"));
        Assert.True(second.TrySave());

        first.Add(dir.File("two"));
        Assert.True(first.TrySave());

        Assert.Equal([dir.File("two")], RecentFiles.Load(store).Files);
    }

    [Fact]
    public void TrySave_OverAStoreThatCannotBeParsed_WritesItsOwnList()
    {
        using var dir = new TempDir();
        string store = dir.File("recent.json");
        RecentFiles first = RecentFiles.Load(store);
        first.Add(dir.File("one"));
        Assert.True(first.TrySave());
        File.WriteAllText(store, "not json");

        first.Add(dir.File("two"));
        Assert.True(first.TrySave());

        Assert.Equal([dir.File("two"), dir.File("one")], RecentFiles.Load(store).Files);
    }
}
