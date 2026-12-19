using System.Text.Json;
using Shared.Core;

namespace Shared.Core.Tests.Config;

/// <summary>
/// The trusted folders: the folder a trust is given to, the segments a trust covers, what a link carries, and what a malformed or unreadable
/// store does. Every store is in the test's own folder.
/// </summary>
public class TrustedFoldersTests
{
    [Fact]
    public void FolderFor_gives_the_closest_repository_over_an_outer_one()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("outer/.git"));
        Directory.CreateDirectory(dir.File("outer/inner/deep"));
        File.WriteAllText(dir.File("outer/inner/.git"), "gitdir: ../.git/modules/inner");
        string file = dir.File("outer/inner/deep/logvu.json");
        File.WriteAllText(file, "{}");

        Assert.Equal(dir.File("outer/inner"), TrustedFolders.FolderFor(file));
    }

    [Fact]
    public void FolderFor_counts_a_git_file_as_a_repository()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("worktree/docs"));
        File.WriteAllText(dir.File("worktree/.git"), "gitdir: /elsewhere/.git/worktrees/worktree");
        string file = dir.File("worktree/docs/logvu.json");
        File.WriteAllText(file, "{}");

        Assert.Equal(dir.File("worktree"), TrustedFolders.FolderFor(file));
    }

    [Fact]
    public void FolderFor_without_a_repository_is_the_files_own_folder()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("plain"));
        string file = dir.File("plain/logvu.json");
        File.WriteAllText(file, "{}");

        Assert.Equal(dir.File("plain"), TrustedFolders.FolderFor(file));
    }

    [Fact]
    public void FolderFor_looks_for_the_repository_of_a_link_target_not_of_the_link()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("repo/.git"));
        Directory.CreateDirectory(dir.File("repo/sub"));
        Directory.CreateDirectory(dir.File("home"));
        File.WriteAllText(dir.File("repo/sub/logvu.json"), "{}");
        File.CreateSymbolicLink(dir.File("home/logvu.json"), dir.File("repo/sub/logvu.json"));

        Assert.Equal(dir.File("repo"), TrustedFolders.FolderFor(dir.File("home/logvu.json")));
    }

    [Fact]
    public void A_trusted_folder_covers_the_files_below_it()
    {
        using var dir = new TempDir();
        var trusted = new TrustedFolders(dir.File("trusted.json"));
        Assert.True(trusted.TryTrust(dir.File("a")));

        Assert.True(trusted.IsTrusted(dir.File("a/b/c/logvu.json")));
        Assert.True(trusted.IsTrusted(dir.File("a/logvu.json")));
        Assert.False(trusted.IsTrusted(dir.File("other/logvu.json")));
    }

    [Fact]
    public void A_trust_compares_whole_path_segments()
    {
        using var dir = new TempDir();
        var trusted = new TrustedFolders(dir.File("trusted.json"));
        Assert.True(trusted.TryTrust(dir.File("a/b")));

        Assert.False(trusted.IsTrusted(dir.File("a/bc/logvu.json")));
        Assert.True(trusted.IsTrusted(dir.File("a/b/logvu.json")));
    }

    [Fact]
    public void A_link_carries_the_trust_of_its_target_and_not_of_its_own_folder()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("repo/.git"));
        Directory.CreateDirectory(dir.File("repo/sub"));
        Directory.CreateDirectory(dir.File("home"));
        File.WriteAllText(dir.File("repo/sub/logvu.json"), "{}");
        File.CreateSymbolicLink(dir.File("home/logvu.json"), dir.File("repo/sub/logvu.json"));
        string link = dir.File("home/logvu.json");

        var ownFolder = new TrustedFolders(dir.File("own.json"));
        Assert.True(ownFolder.TryTrust(dir.File("home")));
        Assert.False(ownFolder.IsTrusted(link));

        var repo = new TrustedFolders(dir.File("repo.json"));
        Assert.True(repo.TryTrust(TrustedFolders.FolderFor(link)));
        Assert.True(repo.IsTrusted(link));
    }

    [Fact]
    public void TryTrust_saves_the_folder_once_and_IsTrusted_then_holds()
    {
        using var dir = new TempDir();
        string store = dir.File("trusted.json");
        var trusted = new TrustedFolders(store);

        Assert.True(trusted.TryTrust(dir.File("a")));
        Assert.True(trusted.TryTrust(dir.File("a")));

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(store));
        Assert.Single(document.RootElement.GetProperty("folders").EnumerateArray());
        Assert.True(new TrustedFolders(store).IsTrusted(dir.File("a/logvu.json")));
    }

    [Fact]
    public void TryTrust_does_not_overwrite_a_store_that_is_malformed()
    {
        using var dir = new TempDir();
        string store = dir.File("trusted.json");
        const string malformed = "{ \"folders\": [ \"/a\"";
        File.WriteAllText(store, malformed);

        Assert.False(new TrustedFolders(store).TryTrust(dir.File("a")));

        Assert.Equal(malformed, File.ReadAllText(store));
    }

    [Fact]
    public void Entries_that_are_not_fully_qualified_are_ignored()
    {
        using var dir = new TempDir();
        string store = dir.File("trusted.json");
        string relative = Path.Combine("relative-trust-" + Guid.NewGuid().ToString("N"), "folder");
        File.WriteAllText(store, "{ \"folders\": [ \"" + relative.Replace("\\", "\\\\") + "\", \"\", null ] }");

        var trusted = new TrustedFolders(store);

        Assert.False(trusted.IsTrusted(Path.Combine(Path.GetFullPath(relative), "logvu.json")));
        Assert.False(trusted.IsTrusted(Path.Combine(Path.GetFullPath(relative), "deeper", "logvu.json")));
    }

    [Fact]
    public void Entries_of_another_instance_are_kept_when_this_one_trusts_a_folder()
    {
        using var dir = new TempDir();
        string store = dir.File("trusted.json");
        var first = new TrustedFolders(store);
        var second = new TrustedFolders(store);

        Assert.True(first.TryTrust(dir.File("one")));
        Assert.True(second.TryTrust(dir.File("two")));
        Assert.True(first.TryTrust(dir.File("three")));

        Assert.True(first.IsTrusted(dir.File("one/logvu.json")));
        Assert.True(first.IsTrusted(dir.File("two/logvu.json")));
        Assert.True(second.IsTrusted(dir.File("three/logvu.json")));
    }

    [Fact]
    public void A_store_that_cannot_be_read_trusts_nothing_and_does_not_throw()
    {
        using var dir = new TempDir();
        string store = dir.File("store-is-a-folder");
        Directory.CreateDirectory(store);
        var trusted = new TrustedFolders(store);

        Assert.False(trusted.IsTrusted(dir.File("a/logvu.json")));
        Assert.False(trusted.TryTrust(dir.File("a")));
    }

    [Fact]
    public void A_store_path_must_not_be_empty()
    {
        Assert.Throws<ArgumentException>(() => new TrustedFolders(string.Empty));
    }

    [Fact]
    public void The_default_store_is_trusted_json_beside_the_recent_list()
    {
        string? recent = RecentFiles.DefaultStorePathFor("logvu");
        string? trusted = TrustedFolders.DefaultStorePathFor("logvu");

        Assert.NotNull(trusted);
        Assert.Equal("trusted.json", Path.GetFileName(trusted));
        Assert.Equal(Path.GetDirectoryName(recent), Path.GetDirectoryName(trusted));
    }
}

public class TrustedFolderDirectoryTests
{
    [Fact]
    public void Directory_trust_is_inherited_and_removing_parent_preserves_child()
    {
        using var dir = new TempDir();
        var trusted = new TrustedFolders(dir.File("trusted.json"));
        string parent = dir.File("parent");
        string child = dir.File("parent/child");
        Assert.True(trusted.TryTrust(parent));
        Assert.True(trusted.IsDirectoryTrusted(child));
        Assert.True(trusted.TryTrust(child));
        Assert.True(trusted.TryRemove(parent));
        Assert.False(trusted.IsDirectoryTrusted(parent));
        Assert.True(new TrustedFolders(dir.File("trusted.json")).IsDirectoryTrusted(child));
    }

    [Fact]
    public void Directory_link_inherits_target_trust()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("target/child"));
        Directory.CreateSymbolicLink(dir.File("link"), dir.File("target"));
        var trusted = new TrustedFolders(dir.File("trusted.json"));
        Assert.True(trusted.TryTrust(dir.File("target")));
        Assert.True(trusted.IsDirectoryTrusted(dir.File("link/child")));
    }
}
