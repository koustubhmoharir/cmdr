using Shared.Tui;
using Terminal.Gui.Input;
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
    public void Locator_down_keeps_edits_and_moves_to_list_only_for_current_folder()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha")), Body);
        static IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D.WithAlt);
            Type(h, "missing");
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
            Assert.Equal("missing", h.Path.Text);
            Press(h, Key.D.WithAlt);
            Type(h, "al");
            var popup = h.Browser.Active.PathPopup;
            foreach (bool tick in WaitFor(() => popup.Visible, "completion")) yield return tick;
            Press(h, Key.Esc);
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
            Assert.Equal("al", h.Path.Text);
            h.Path.Text = "";
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
            Press(h, Key.Esc);
            Press(h, Key.D.WithAlt);
            Press(h, Key.End);
            Type(h, System.IO.Path.DirectorySeparatorChar.ToString());
            foreach (bool tick in WaitFor(() => popup.Visible, "folder suggestions")) yield return tick;
            Press(h, Key.Esc);
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root + System.IO.Path.DirectorySeparatorChar, h.Path.Text);
            Press(h, Key.CursorDown);
            Assert.True(h.List.HasFocus);
            Press(h, Key.D.WithAlt);
            Press(h, Key.CursorDown);
            Assert.True(h.List.HasFocus);
            h.List.Open(System.IO.Path.GetPathRoot(h.Root)!);
            Press(h, Key.D.WithAlt);
            h.Path.Text = "";
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Locator_tab_submits_edits_without_suggestions(bool shift, bool valid)
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha")), Body);
        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D.WithAlt);
            Type(h, valid ? "alpha" : "missing");
            if (valid)
            {
                foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible, "completion")) yield return tick;
                Press(h, Key.Esc);
            }
            Press(h, shift ? Key.Tab.WithShift : Key.Tab);
            yield return true;
            if (valid)
            {
                Assert.Equal(System.IO.Path.Combine(h.Root, "alpha"), h.List.Folder);
                Assert.True(h.List.HasFocus);
            }
            else
            {
                Assert.True(h.Path.HasFocus);
                Assert.Equal("missing", h.Path.Text);
                Assert.Contains("does not exist", Assert.Single(h.Host.Info));
            }
        }
    }

    [Fact]
    public void Locator_shift_tab_submits_highlighted_completion()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha")), Body);
        static IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D.WithAlt);
            Type(h, "al");
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible, "completion")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.Equal(System.IO.Path.Combine(h.Root, "alpha"), h.List.Folder);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Locator_completion_preserves_wide_text_and_clicks_on_border()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "界alpha")), Run);

        static IEnumerable<bool> Run(Harness h)
        {
            Press(h, Terminal.Gui.Input.Key.D.WithAlt);
            Type(h, "界a");
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible, "path completion")) yield return tick;
            Assert.Contains("界 a ─", Row(h, 0));
            var point = h.Path.ViewportToScreen(new System.Drawing.Point(5, 0));
            h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse
            {
                Flags = Terminal.Gui.Input.MouseFlags.LeftButtonClicked,
                ScreenPosition = point
            });
            yield return true;
            Assert.True(h.Path.HasFocus);
            Assert.Equal("界a", h.Path.Text);
        }
    }

    [Fact]
    public void Locator_completion_border_follows_horizontally_scrolled_caret()
    {
        string name = new('a', 60);
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, name)), Run, width: 40);

        IEnumerable<bool> Run(Harness h)
        {
            Press(h, Terminal.Gui.Input.Key.D.WithAlt);
            Type(h, name[..50]);
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible, "path completion")) yield return tick;
            Assert.True(h.Path.ScrollOffset > 0);
            Assert.False(h.Browser.Active.PathPopup.ShowTopBorder);
            int caret = h.Path.Cursor.Position!.Value.X;
            string row = Row(h, 0);
            Assert.Equal(' ', row[caret]);
            Assert.Equal('─', row[caret + 1]);
        }
    }

    [Fact]
    public void Locator_completion_uses_full_border_when_caret_is_at_the_right_edge()
    {
        string name = new('a', 23);
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, name)), h => Run(h));

        IEnumerable<bool> Run(Harness h)
        {
            Press(h, Terminal.Gui.Input.Key.D.WithAlt);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + name);
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible, "path completion")) yield return tick;
            var popup = h.Browser.Active.PathPopup;
            Assert.True(popup.ShowTopBorder);
            Assert.Contains('┌', Row(h, 1));
            Assert.Contains("│" + name[..5], Row(h, 2));
        }
    }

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
