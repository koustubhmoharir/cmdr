using Shared.Tui;
using Termex;

namespace Termex.Tests;

public class BrowserLocatorTests
{
    [Fact]
    public void Reads_nearest_repository_and_unborn_branch()
    {
        using var tree = new Tree();
        tree.Write(".git/HEAD", "ref: refs/heads/outer\n");
        tree.Write("nested/.git/HEAD", "ref: refs/heads/new/topic\n");
        Directory.CreateDirectory(tree.PathOf("nested/child"));
        Assert.Equal("new/topic", BrowserGitMetadata.Branch(tree.PathOf("nested/child")));
        Assert.Equal("outer", BrowserGitMetadata.Branch(tree.Root));
    }

    [Fact]
    public void Reads_relative_and_absolute_gitdir_and_detached_head()
    {
        using var tree = new Tree();
        tree.Write("metadata/HEAD", "0123456789abcdef\n");
        tree.Write("work/.git", "gitdir: ../metadata\n");
        Assert.Equal("0123456", BrowserGitMetadata.Branch(tree.PathOf("work")));
        tree.Write("work/.git", $"gitdir: {tree.PathOf("metadata")}\n");
        Assert.Equal("0123456", BrowserGitMetadata.Branch(tree.PathOf("work")));
    }

    [Fact]
    public void Missing_or_invalid_metadata_is_hidden()
    {
        using var tree = new Tree();
        Assert.Null(BrowserGitMetadata.Branch(tree.Root));
        tree.Write(".git/HEAD", "not a head");
        Assert.Null(BrowserGitMetadata.Branch(tree.Root));
    }

    [Fact]
    public void Branch_yields_space_to_path_and_truncates_by_columns()
    {
        Assert.Equal("3 items", BrowserPane.StatusWithBranch("3 items", "feature", 29));
        string status = BrowserPane.StatusWithBranch("3 items", "界界界界", 32);
        Assert.StartsWith("⎇ ", status);
        Assert.EndsWith("  3 items", status);
        Assert.True(TextWidth.Columns(status) <= 32 - 18);
    }

    private sealed class Tree : IDisposable
    {
        internal string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        internal Tree() => Directory.CreateDirectory(Root);
        internal string PathOf(string path) => System.IO.Path.Combine(Root, path);
        internal void Write(string path, string content)
        {
            string full = PathOf(path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        public void Dispose() => Directory.Delete(Root, true);
    }
}

public sealed partial class BrowserViewTests
{
    [Fact]
    public void Locator_shows_branch_on_navigation_and_refresh_with_separator()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, ".git"));
            File.WriteAllText(System.IO.Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/first\n");
            Directory.CreateDirectory(System.IO.Path.Combine(root, "nested", ".git"));
            File.WriteAllText(System.IO.Path.Combine(root, "nested", ".git", "HEAD"), "ref: refs/heads/second\n");
        }, h => Run(h));

        static IEnumerable<bool> Run(Harness h)
        {
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.Contains("first"), "initial branch")) yield return tick;
            Assert.Contains('─', Row(h, h.List.FrameToScreen().Y - 1));
            h.List.Open(System.IO.Path.Combine(h.Root, "nested"));
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.Contains("second"), "nested branch")) yield return tick;
            File.WriteAllText(System.IO.Path.Combine(h.Root, "nested", ".git", "HEAD"), "ref: refs/heads/third\n");
            Press(h, Terminal.Gui.Input.Key.F5);
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.Contains("third"), "refreshed branch")) yield return tick;
        }
    }
}
