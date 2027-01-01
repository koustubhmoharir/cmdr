using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Termex;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex.Tests;

public sealed partial class BrowserViewTests
{
    [Fact]
    public void Status_follows_the_path_and_is_at_the_right_edge_while_the_path_is_typed()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body, width: 120);

        IEnumerable<bool> Body(Harness h)
        {
            Label status = h.Browser.StatusLabel;
            string name = System.IO.Path.GetFileName(h.Root);
            void AssertFollows(string folder, string text)
            {
                // Nothing is left behind where the status was before.
                Assert.EndsWith($"› {folder}  {text}", Row(h, 0).TrimEnd(), StringComparison.Ordinal);
                Assert.True(status.FrameToScreen().Right < 120);
            }

            yield return true;
            AssertFollows(name, "1 item");

            Press(h, Key.D.WithAlt);
            yield return true;
            Assert.Equal(120, status.FrameToScreen().Right);
            Assert.Equal(120 - status.Frame.Width - 1, h.Path.Frame.Width);
            Assert.EndsWith("1 item", Row(h, 0), StringComparison.Ordinal);
            Press(h, Key.Esc);
            yield return true;
            AssertFollows(name, "1 item");

            h.List.Open(System.IO.Path.Combine(h.Root, "sub"));
            foreach (bool tick in WaitFor(() => !h.List.IsLoading && status.Text == "0 items", "The subfolder")) yield return tick;
            yield return true;
            AssertFollows("sub", "0 items");
        }
    }

    [Fact]
    public void Status_is_at_the_right_edge_when_a_long_path_leaves_no_room_after_it()
    {
        string deep = System.IO.Path.Combine(new string('a', 30), new string('b', 30));
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, deep)), Body, width: 40);

        IEnumerable<bool> Body(Harness h)
        {
            h.List.Open(System.IO.Path.Combine(h.Root, deep));
            foreach (bool tick in WaitFor(() => !h.List.IsLoading && h.Browser.StatusLabel.Text == "0 items", "The deep folder")) yield return tick;
            yield return true;
            System.Drawing.Rectangle status = h.Browser.StatusLabel.FrameToScreen();
            Assert.Equal(40, status.Right);
            Assert.EndsWith("0 items", Row(h, 0), StringComparison.Ordinal);
            Assert.Contains("…", Row(h, 0)[..status.X]);
        }
    }

    [Fact]
    public void A_click_right_of_the_status_gives_the_list_the_focus_and_one_on_the_status_opens_the_file_types()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.cs")), Body, width: 160);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            System.Drawing.Rectangle status = h.Browser.StatusLabel.FrameToScreen();
            Assert.True(status.Right < 150);
            List<FileTypeMenu> menus = CatchFileTypes(h);
            Click(h, status.Location);
            yield return true;
            Assert.Equal(status, Assert.Single(menus).Anchor);
            Assert.False(h.Path.HasFocus);

            // The blank column after the last folder, before the status, types the path.
            Click(h, new System.Drawing.Point(status.Left - 1, 0));
            yield return true;
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root, h.Path.SelectedText);
            Press(h, Key.Esc);
            yield return true;

            // Right of the status, near it and at the far edge, is not the path's: the list takes the focus.
            foreach (int column in new[] { status.Right, 159 })
            {
                Click(h, new System.Drawing.Point(column, 0));
                yield return true;
                Assert.False(h.Path.HasFocus, $"Column {column}");
                Assert.True(h.List.HasFocus, $"Column {column}");
                Assert.Single(menus);
            }

            // Both sides of a split have their status after their own path. A click right of the other side's status makes it the active one, with its
            // list focused; a click right of this side's status makes this side active again.
            BrowserPane first = h.Browser.Active;
            Press(h, Key.F6);
            foreach (bool tick in WaitFor(() => h.Browser.Other is not null && !h.List.IsLoading && h.List.Entries.Count > 0, "The split")) yield return tick;
            yield return true;
            BrowserPane other = h.Browser.Other!;
            string after = System.IO.Path.GetFileName(h.Root) + "  1 item";
            Assert.Equal(3, Row(h, 0).Split(after).Length);
            Click(h, new System.Drawing.Point(other.StatusLabel.FrameToScreen().Right + 1, 0));
            yield return true;
            Assert.Same(other, h.Browser.Active);
            Assert.True(other.List.HasFocus);
            Assert.False(other.PathBox.HasFocus);
            Click(h, new System.Drawing.Point(first.StatusLabel.FrameToScreen().Right + 1, 0));
            yield return true;
            Assert.Same(first, h.Browser.Active);
            Assert.False(first.PathBox.HasFocus);
            Assert.True(first.List.HasFocus);
        }
    }

    [Fact]
    public void The_branch_and_the_gap_after_it_edit_the_path_and_the_count_opens_the_file_types()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, ".git"));
            File.WriteAllText(System.IO.Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/my_main\n");
            Touch(System.IO.Path.Combine(root, "a.cs"));
        }, Body, width: 160);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.StartsWith("(my_main)  ", StringComparison.Ordinal), "The branch")) yield return tick;
            yield return true;
            System.Drawing.Rectangle status = h.Browser.StatusLabel.FrameToScreen();
            int branch = "(my_main)".Length;
            Assert.Equal(status.Left + branch + 2, h.Browser.Active.StatusBounds.Left);
            Assert.Equal(status.Right, h.Browser.Active.StatusBounds.Right);
            List<FileTypeMenu> menus = CatchFileTypes(h);

            // The first and the last column of the branch, and the two of the gap, edit the path.
            foreach (int column in new[] { status.Left, status.Left + branch - 1, status.Left + branch, status.Left + branch + 1 })
            {
                Click(h, new System.Drawing.Point(column, status.Top));
                yield return true;
                Assert.True(h.Path.HasFocus, $"Column {column}");
                Assert.Equal(h.Root, h.Path.SelectedText);
                Press(h, Key.Esc);
                yield return true;
            }

            // The first column of the count opens the file types, with the anchor after the branch.
            Click(h, new System.Drawing.Point(status.Left + branch + 2, status.Top));
            yield return true;
            Assert.False(h.Path.HasFocus);
            Assert.Equal(new System.Drawing.Rectangle(status.Left + branch + 2, status.Top, status.Width - branch - 2, 1), Assert.Single(menus).Anchor);
            menus.Clear();

            // Right of the status, near it and at the far edge, the list takes the focus and nothing opens.
            foreach (int column in new[] { status.Right, 159 })
            {
                Click(h, new System.Drawing.Point(column, status.Top));
                yield return true;
                Assert.False(h.Path.HasFocus, $"Column {column}");
                Assert.True(h.List.HasFocus, $"Column {column}");
                Assert.Empty(menus);
            }
        }
    }

    [Fact]
    public void In_the_name_find_the_branch_in_the_header_is_the_headers_path_and_its_count_opens_the_file_types()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, ".git"));
            File.WriteAllText(System.IO.Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/my_main\n");
            Touch(System.IO.Path.Combine(root, "a.cs"));
        }, Body, width: 160);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.StartsWith("(my_main)  ", StringComparison.Ordinal), "The branch")) yield return tick;
            Press(h, Key.F.WithCtrl);
            foreach (bool tick in WaitFor(() => h.Browser.Active.PreviewHeaderView.Visible, "The name find")) yield return tick;
            yield return true;
            System.Drawing.Rectangle status = h.Browser.Active.PreviewHeaderView.StatusBounds;
            int branch = "(my_main)".Length;
            Assert.StartsWith("(my_main)  ", Row(h, status.Top)[status.Left..]);
            Assert.Equal(status.Left + branch + 2, h.Browser.Active.StatusBounds.Left);
            List<FileTypeMenu> menus = CatchFileTypes(h);

            // The branch and the gap are the header's path, which takes no click for the file types.
            Click(h, new System.Drawing.Point(status.Left, status.Top));
            Click(h, new System.Drawing.Point(status.Left + branch + 1, status.Top));
            yield return true;
            Assert.Empty(menus);

            Click(h, new System.Drawing.Point(status.Left + branch + 2, status.Top));
            yield return true;
            Assert.Equal(h.Browser.Active.StatusBounds, Assert.Single(menus).Anchor);
            Assert.Equal(status.Left + branch + 2, Assert.Single(menus).Anchor.Left);
        }
    }

    [Fact]
    public void The_branch_and_the_filter_have_their_own_colours_in_the_path_row_and_in_the_name_find()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, ".git"));
            File.WriteAllText(System.IO.Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/my_main\n");
            Touch(System.IO.Path.Combine(root, "a.cs"));
        }, Body, width: 120);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Active.SetFileType(new FileTypeFilter(".cs", entry => entry.Name.EndsWith(".cs", StringComparison.Ordinal)));
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.Contains("(my_main)", StringComparison.Ordinal), "The branch")) yield return tick;

            void AssertColours()
            {
                string row = Row(h, 0);
                int branch = row.IndexOf("(my_main)  ", StringComparison.Ordinal);
                int filter = row.LastIndexOf(", .cs", StringComparison.Ordinal);
                Assert.True(branch >= 0 && filter > branch, row);
                Attribute At(int column) => h.App.Driver!.Contents![0, column].Attribute!.Value;
                Attribute text = At(filter - 1);
                Assert.Equal(PickerColors.Repo, At(branch).Foreground);
                Assert.Equal(PickerColors.Repo, At(branch + "(my_main)".Length - 1).Foreground);
                Assert.NotEqual(PickerColors.Repo, text.Foreground);
                Assert.Equal(text, At(filter));
                Assert.Equal(text, At(filter + 1));
                Attribute block = SelectionColors.OnOwnColor(text with { Style = TextStyle.Bold }, h.App.Driver!.DefaultAttribute, dimmed: false);
                Assert.Equal(block, At(filter + 2));
                Assert.Equal(block, At(filter + 4));
                Assert.NotEqual(text.Background, block.Background);
            }

            yield return true;
            AssertColours();

            // With no words the name find counts the recent files, and names the filter that applies to them.
            Press(h, Key.F.WithCtrl);
            foreach (bool tick in WaitFor(() => h.Browser.StatusLabel.Text.EndsWith("Recent, 0 files, .cs", StringComparison.Ordinal), "The name find")) yield return tick;
            yield return true;
            Assert.True(h.Browser.Active.PreviewHeaderView.Visible);
            Assert.EndsWith("Recent, 0 files, .cs", Row(h, 0), StringComparison.Ordinal);
            AssertColours();
        }
    }
}
