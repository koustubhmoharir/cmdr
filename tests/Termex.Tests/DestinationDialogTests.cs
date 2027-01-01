using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed partial class BrowserViewTests
{
    [Fact]
    public void Copy_destination_enter_dismisses_unselected_list_and_escape_cancels()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            Touch(System.IO.Path.Combine(root, "suffix.txt"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.C.WithAlt);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var field = Assert.Single(dialog.SubViews.OfType<TextField>());
            var popup = Assert.Single(dialog.SubViews.OfType<CompletionPopup>());
            Assert.Equal(h.Root, field.Text);
            Type(h, "su");
            foreach (bool tick in WaitFor(() => popup.Visible, "Destination completions")) yield return tick;
            Assert.Equal("sub" + System.IO.Path.DirectorySeparatorChar, Assert.Single(popup.Rows).Text);
            Press(h, Key.Enter);
            yield return true;
            Assert.Same(dialog, DialogScope.Of(h.Browser)!.TopDialog);
            Assert.Empty(h.Host.Jobs);
            Assert.False(popup.Visible);
            Assert.Equal("su", field.Text);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Destination cancelled")) yield return tick;
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void Copy_destination_down_reopens_the_list_that_escape_closed()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.C.WithAlt);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var field = Assert.Single(dialog.SubViews.OfType<TextField>());
            var popup = Assert.Single(dialog.SubViews.OfType<CompletionPopup>());
            Type(h, "su");
            foreach (bool tick in WaitFor(() => popup.Visible, "Destination completions")) yield return tick;
            Press(h, Key.Esc);
            Assert.False(popup.Visible);
            Press(h, Key.CursorDown);
            foreach (bool tick in WaitFor(() => popup.Visible, "Destination completions again")) yield return tick;
            Assert.Equal(-1, popup.Selected);
            Assert.True(field.HasFocus);
            Press(h, Key.Esc);
            Assert.False(popup.Visible);
            Assert.Same(dialog, DialogScope.Of(h.Browser)!.TopDialog);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Destination cancelled")) yield return tick;
        }
    }

    [Fact]
    public void Copy_destination_mouse_completes_a_folder_and_enter_submits_it()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.C.WithAlt);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var field = Assert.Single(dialog.SubViews.OfType<TextField>());
            var popup = Assert.Single(dialog.SubViews.OfType<CompletionPopup>());
            Type(h, "su");
            foreach (bool tick in WaitFor(() => popup.Visible, "Destination completions")) yield return tick;
            Assert.False(popup.ShowTopBorder);
            Assert.Contains("su ─", Row(h, field.FrameToScreen().Y));
            Assert.Contains("│sub", Row(h, popup.FrameToScreen().Y));
            var point = popup.ViewportToScreen(new System.Drawing.Point(2, 0));
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            yield return true;
            Assert.Equal("sub" + System.IO.Path.DirectorySeparatorChar, field.Text);
            Assert.Empty(h.Host.Jobs);
            Press(h, Key.I.WithAlt);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "Copy job")) yield return tick;
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub") + System.IO.Path.DirectorySeparatorChar, h.Host.Jobs[0].Destination);
            Assert.True(h.Host.Jobs[0].CreateDestination);
        }
    }

    [Fact]
    public void Destination_tab_traverses_when_list_closed_and_shift_tab_closes_list()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.C.WithAlt);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var field = Assert.Single(dialog.SubViews.OfType<TextField>());
            var popup = Assert.Single(dialog.SubViews.OfType<CompletionPopup>());
            Press(h, Key.Tab);
            yield return true;
            Assert.False(field.HasFocus);
            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.True(field.HasFocus);
            Type(h, "su");
            foreach (bool tick in WaitFor(() => popup.Visible, "Destination completions")) yield return tick;
            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.False(field.HasFocus);
            Assert.False(popup.Visible);
            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => DialogScope.Of(h.Browser)!.TopDialog == null, "Destination cancelled")) yield return tick;
        }
    }

    [Fact]
    public void Move_destination_highlighted_enter_completes_before_submitting()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub", "nested"));
        }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.M.WithAlt);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var field = Assert.Single(dialog.SubViews.OfType<TextField>());
            var popup = Assert.Single(dialog.SubViews.OfType<CompletionPopup>());
            Type(h, "su");
            foreach (bool tick in WaitFor(() => popup.Visible, "Destination completions")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.Enter);
            yield return true;
            Assert.Same(dialog, DialogScope.Of(h.Browser)!.TopDialog);
            Assert.Empty(h.Host.Jobs);
            Assert.Equal("sub" + System.IO.Path.DirectorySeparatorChar, field.Text);
            foreach (bool tick in WaitFor(() => popup.Visible, "Nested completions")) yield return tick;
            Assert.Equal("nested" + System.IO.Path.DirectorySeparatorChar, Assert.Single(popup.Rows).Text);
            Press(h, Key.Esc);
            yield return true;
            Assert.False(popup.Visible);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.Host.Jobs.Count == 1, "Move job")) yield return tick;
            Assert.Equal(FileJobKind.Move, h.Host.Jobs[0].Kind);
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub") + System.IO.Path.DirectorySeparatorChar, h.Host.Jobs[0].Destination);
        }
    }

    [Fact]
    public void Path_dialog_toggles_parents_with_keyboard_and_mouse_and_preserves_answer()
    {
        Scenario(_ => { }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            BrowserPathDialog.Answer? answer = null;
            BrowserPathDialog.Ask(h.App, h.Browser, "New", h.Root, ["_File", "F_older"],
                new("name", 1, true), value => answer = value);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var field = Assert.Single(dialog.SubViews.OfType<TextField>());
            Assert.Contains("[x] Create intermediate directories", Row(h, field.FrameToScreen().Y + dialog.Viewport.Height - 1));
            Press(h, Key.I.WithAlt);
            yield return true;
            Assert.True(field.HasFocus);
            Assert.Contains("[ ] Create intermediate directories", Row(h, field.FrameToScreen().Y + dialog.Viewport.Height - 1));
            Press(h, Key.Tab);
            Press(h, Key.Space);
            yield return true;
            Assert.Contains("[x] Create intermediate directories", Row(h, field.FrameToScreen().Y + dialog.Viewport.Height - 1));
            var toggle = dialog.SubViews.First(view => view.CanFocus && view != field);
            var point = toggle.ViewportToScreen(new System.Drawing.Point(10, 0));
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            yield return true;
            Assert.Contains("[ ] Create intermediate directories", Row(h, point.Y));
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => answer.HasValue, "Path accepted")) yield return tick;
            Assert.Equal(new BrowserPathDialog.Answer("name", 1, false), answer);
        }
    }

    [Fact]
    public void New_path_folder_completion_enter_is_safe()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body,
            prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            BrowserPathDialog.Answer? answer = null;
            BrowserPathDialog.Ask(h.App, h.Browser, "New", h.Root, ["_File", "F_older"],
                new("", 1), value => answer = value);
            yield return true;
            var dialog = Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            var popup = Assert.Single(dialog.SubViews.OfType<CompletionPopup>());
            Type(h, "su");
            foreach (bool tick in WaitFor(() => popup.Visible, "New path completions")) yield return tick;
            Assert.Equal("sub" + System.IO.Path.DirectorySeparatorChar, Assert.Single(popup.Rows).Text);
            Press(h, Key.Enter);
            yield return true;
            Assert.Null(answer);
            Assert.False(popup.Visible);
            Press(h, Key.I.WithAlt);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => answer.HasValue, "New path accepted")) yield return tick;
            Assert.Equal(new BrowserPathDialog.Answer("su", 1, true), answer);
        }
    }

    [Fact]
    public void New_path_folder_button_overrides_file_default()
    {
        Scenario(_ => { }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            BrowserPathDialog.Answer? answer = null;
            BrowserPathDialog.Ask(h.App, h.Browser, "New", h.Root, ["_File", "F_older"],
                new("name", 0), value => answer = value);
            yield return true;
            Press(h, Key.Tab);
            Press(h, Key.Tab);
            Press(h, Key.CursorRight);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => answer.HasValue, "Folder selected")) yield return tick;
            Assert.Equal(new BrowserPathDialog.Answer("name", 1), answer);
        }
    }

    [Fact]
    public void New_path_creates_nested_file_and_reveals_it_before_opening()
    {
        Scenario(_ => { }, Body, prepare: h => DialogScope.Mark(h.Window));

        IEnumerable<bool> Body(Harness h)
        {
            string parent = System.IO.Path.Combine(h.Root, "missing", "nested");
            string path = System.IO.Path.Combine(parent, "note.txt");
            Press(h, Key.N.WithCtrl);
            yield return true;
            Assert.IsType<BrowserPathDialog>(DialogScope.Of(h.Browser)!.TopDialog);
            Type(h, System.IO.Path.Combine("missing", "nested", "note.txt"));
            Press(h, Key.I.WithAlt);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => !h.List.IsLoading && h.List.Folder == parent && h.List.Current?.Name == "note.txt", "New file revealed")) yield return tick;
            Assert.True(File.Exists(path));
            Assert.Equal(0, new FileInfo(path).Length);
            Assert.True(h.List.HasFocus);
            Assert.Empty(h.Host.Opened);
            Assert.Empty(h.Host.Errors);
            Press(h, Key.Enter);
            yield return true;
            Assert.Equal(new[] { path }, h.Host.Opened);
        }
    }
}
