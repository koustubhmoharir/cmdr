using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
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
        Assert.Equal("3 items", BrowserStatus.Of("3 items", "", "feature", 29).Full);
        string status = BrowserStatus.Of("3 items", "", "界界界界", 32).Full;
        Assert.StartsWith("(界", status);
        Assert.EndsWith(")  3 items", status);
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
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
            var popup = h.Browser.Active.PathPopup;
            foreach (bool tick in WaitFor(() => popup.Visible, "completion")) yield return tick;
            Press(h, Key.Esc);
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
            Assert.True(popup.Visible);
            Assert.Equal("." + System.IO.Path.DirectorySeparatorChar + "al", h.Path.Text);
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

            // The list comes back, and the focus stays in the path.
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
            Assert.True(popup.Visible);
            Assert.Equal(-1, popup.Selected);
            Press(h, Key.Esc);
            Press(h, Key.Esc);
            Assert.True(h.List.HasFocus);

            // The selected text of Alt+D suggests nothing.
            Press(h, Key.D.WithAlt);
            Press(h, Key.CursorDown);
            Assert.True(h.List.HasFocus);

            // Nor does an empty folder.
            h.List.Open(System.IO.Path.Combine(h.Root, "alpha"));
            foreach (bool tick in WaitFor(() => !h.List.IsLoading && h.List.Folder.EndsWith("alpha", StringComparison.Ordinal), "alpha")) yield return tick;
            Press(h, Key.D.WithAlt);
            Press(h, Key.End);
            Type(h, System.IO.Path.DirectorySeparatorChar.ToString());
            Press(h, Key.CursorDown);
            Assert.False(popup.Visible);
            Assert.True(h.List.HasFocus);
            h.List.Open(System.IO.Path.GetPathRoot(h.Root)!);
            Press(h, Key.D.WithAlt);
            h.Path.Text = "";
            Press(h, Key.CursorDown);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void Locator_down_reopens_a_closed_list_and_a_second_down_highlights_its_first_name()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha")), Body);
        static IEnumerable<bool> Body(Harness h)
        {
            var popup = h.Browser.Active.PathPopup;
            Press(h, Key.D.WithAlt);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
            foreach (bool tick in WaitFor(() => popup.Visible, "completion")) yield return tick;
            Press(h, Key.Esc);
            Assert.False(popup.Visible);
            Press(h, Key.CursorDown);
            foreach (bool tick in WaitFor(() => popup.Visible, "the list again")) yield return tick;
            Assert.Equal(-1, popup.Selected);
            Press(h, Key.CursorDown);
            Assert.Equal(0, popup.Selected);
            Assert.True(h.Path.HasFocus);
            Press(h, Key.Esc);
            Assert.False(popup.Visible);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void Locator_down_in_an_empty_location_reopens_the_pins()
    {
        PinScenario(SeedPins, Body);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            recent.Pin(System.IO.Path.Combine(h.Root, "beta"));
            var popup = h.Browser.Active.PathPopup;
            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;
            Press(h, Key.Esc);
            Assert.False(popup.Visible);
            Press(h, Key.CursorDown);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins again")) yield return tick;
            Assert.Single(popup.Rows);
            Assert.Equal(-1, popup.Selected);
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
            Type(h, valid ? "." + System.IO.Path.DirectorySeparatorChar + "alpha" : "missing");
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
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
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
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "界a");
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible, "path completion")) yield return tick;
            Assert.Contains("界 a ─", Row(h, 0));
            var point = h.Path.ViewportToScreen(new System.Drawing.Point(7, 0));
            h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse
            {
                Flags = Terminal.Gui.Input.MouseFlags.LeftButtonClicked,
                ScreenPosition = point
            });
            yield return true;
            Assert.True(h.Path.HasFocus);
            Assert.Equal("." + System.IO.Path.DirectorySeparatorChar + "界a", h.Path.Text);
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
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + name[..50]);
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

    [Fact]
    public void Locator_focus_opens_no_list_and_a_cleared_location_lists_the_pins_which_typing_filters()
    {
        PinScenario(SeedPins, Body);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            string beta = System.IO.Path.Combine(h.Root, "beta");
            string inner = System.IO.Path.Combine(h.Root, "zeta", "inner");
            string file = System.IO.Path.Combine(h.Root, "zeta", "Alpha.txt");
            recent.Add(file);
            foreach (string pin in new[] { inner, beta, file }) recent.Pin(pin);
            var popup = h.Browser.Active.PathPopup;

            Press(h, Key.D.WithAlt);
            foreach (bool tick in WaitFor(() => h.Path.HasFocus && h.Path.SelectedText == h.Root, "The selected location")) yield return tick;
            Assert.False(popup.Visible);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;
            char slash = System.IO.Path.DirectorySeparatorChar;
            Assert.Equal([file, beta + slash, inner + slash], popup.Rows.Select(row => row.Text));
            Assert.Equal(-1, popup.Selected);

            Type(h, "al");
            foreach (bool tick in WaitFor(() => popup.Visible && popup.Rows.Length == 1, "The matching pin")) yield return tick;
            Assert.Equal(file, popup.Rows[0].Text);

            // "zeta" is a folder here and a parent of two pins, but no pin's own name.
            Press(h, Key.D.WithAlt);
            Type(h, "zet");
            foreach (bool tick in WaitFor(() => h.Path.Text == "zet" && h.Path.SelectedLength == 0, "The bare name")) yield return tick;
            Assert.False(popup.Visible);
            Press(h, Key.D.WithAlt);
            Type(h, "." + slash + "zet");
            foreach (bool tick in WaitFor(() => popup.Visible, "The local folder")) yield return tick;
            Assert.Equal(["zeta" + slash], popup.Rows.Select(row => row.Text));
        }
    }

    [Fact]
    public void Locator_tab_on_a_pinned_folder_completes_it_and_lists_its_children()
    {
        PinScenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "one", "alpha", "child")), Body);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            string alpha = System.IO.Path.Combine(h.Root, "one", "alpha");
            recent.Pin(alpha);
            var popup = h.Browser.Active.PathPopup;
            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;
            Press(h, Key.Tab);
            char slash = System.IO.Path.DirectorySeparatorChar;
            Assert.Equal(alpha + slash, h.Path.Text);
            foreach (bool tick in WaitFor(() => popup.Visible && popup.Rows[0].Text == "child" + slash, "The children")) yield return tick;
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void Locator_enter_on_a_highlighted_pin_opens_the_folder_or_the_file()
    {
        PinScenario(SeedPins, Body);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            string inner = System.IO.Path.Combine(h.Root, "zeta", "inner");
            string file = System.IO.Path.Combine(h.Root, "zeta", "Alpha.txt");
            recent.Add(file);
            recent.Pin(file);
            recent.Pin(inner);
            var popup = h.Browser.Active.PathPopup;

            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.Folder == inner && !h.List.IsLoading, "The pinned folder")) yield return tick;
            Assert.True(h.List.HasFocus);
            Assert.Empty(h.Host.Opened);

            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins again")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Opened.Count == 1, "The pinned file")) yield return tick;
            Assert.Equal([file], h.Host.Opened);
        }
    }

    [Fact]
    public void Locator_escape_closes_the_pins_and_a_second_escape_leaves_the_location()
    {
        PinScenario(SeedPins, Body);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            recent.Pin(System.IO.Path.Combine(h.Root, "beta"));
            var popup = h.Browser.Active.PathPopup;
            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;
            Press(h, Key.Esc);
            yield return true;
            Assert.False(popup.Visible);
            Assert.True(h.Path.HasFocus);
            Assert.Equal(string.Empty, h.Path.Text);
            Press(h, Key.Esc);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.Equal(h.Root, h.Path.Text);
        }
    }

    [Fact]
    public void Locator_long_pin_keeps_its_last_segment_in_a_narrow_pane()
    {
        PinScenario(root => { }, Body, width: 40);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            recent.Pin(System.IO.Path.Combine(h.Root, new string('d', 60), "target"));
            var popup = h.Browser.Active.PathPopup;
            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;
            string row = Row(h, popup.ViewportToScreen(new System.Drawing.Point(0, popup.ShowTopBorder ? 1 : 0)).Y);
            Assert.Contains("…", row);
            Assert.Contains("target" + System.IO.Path.DirectorySeparatorChar + "│", row);
        }
    }

    [Fact]
    public void Locator_completion_colours_a_folder_and_an_extension_also_on_the_selected_row()
    {
        PinScenario(SeedPins, Body);

        static IEnumerable<bool> Body(Harness h, RecentFiles recent)
        {
            string file = System.IO.Path.Combine(h.Root, "Alpha.cs");
            recent.Add(file);
            recent.Pin(file);
            recent.Pin(System.IO.Path.Combine(h.Root, "beta"));
            var popup = h.Browser.Active.PathPopup;
            Press(h, Key.D.WithAlt);
            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => popup.Visible, "The pins")) yield return tick;

            Terminal.Gui.Drawing.Attribute Cell(int index, string text)
            {
                int y = popup.ViewportToScreen(new System.Drawing.Point(0, (popup.ShowTopBorder ? 1 : 0) + index)).Y;
                int x = Row(h, y).LastIndexOf(text, StringComparison.Ordinal);
                Assert.True(x >= 0, $"{text} is on row {y}");
                return h.App.Driver!.Contents![y, x].Attribute!.Value;
            }

            var defaults = h.App.Driver!.DefaultAttribute;
            var background = Cell(0, ".cs").Background;
            var folder = PickerColors.FolderName(background, defaults);
            var extension = FileCategoryColors.Of(FileCategories.Of(".cs"), background, defaults)!.Value;
            Assert.Equal(extension, Cell(0, ".cs").Foreground);
            Assert.Equal(folder, Cell(1, "beta").Foreground);

            Press(h, Key.CursorDown);
            Assert.Equal(extension, Cell(0, ".cs").Background);
            Press(h, Key.CursorDown);
            Assert.Equal(folder, Cell(1, "beta").Background);
            Assert.True(Cell(1, "beta").Style.HasFlag(Terminal.Gui.Drawing.TextStyle.Bold));
        }
    }

    private static void SeedPins(string root)
    {
        Directory.CreateDirectory(System.IO.Path.Combine(root, "beta"));
        Directory.CreateDirectory(System.IO.Path.Combine(root, "zeta", "inner"));
        Touch(System.IO.Path.Combine(root, "zeta", "Alpha.txt"));
        Touch(System.IO.Path.Combine(root, "Alpha.cs"));
    }

    // Runs the body in a browser whose host gives a recent list that the body fills and pins. The store is deleted with the test.
    private static void PinScenario(Action<string> setup, Func<Harness, RecentFiles, IEnumerable<bool>> body, int width = 80)
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-pins-{Guid.NewGuid():N}.json");
        try
        {
            Scenario(setup, Begin, width);

            IEnumerable<bool> Begin(Harness h)
            {
                RecentFiles recent = RecentFiles.Load(store);
                h.Host.Recent = folder => new RecentSession(recent, folder, folder, _ => null, File.Exists, Directory.Exists, []);
                return body(h, recent);
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }
}
