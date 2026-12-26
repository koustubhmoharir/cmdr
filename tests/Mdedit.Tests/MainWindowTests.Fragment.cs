using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fragment_hint_accepts_mouse_clicks(bool apply)
    {
        Run(Opened("notes.md", "before"), 80, 15,
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "Edit block source";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
                window.View.SubViews.OfType<SourceEditor>().Single().Text = "after";
            },
            (app, window) =>
            {
                var hint = window.View.SubViews.OfType<Terminal.Gui.Views.Label>().Single(l => l.Text.StartsWith("Edit source", StringComparison.Ordinal));
                var frame = hint.FrameToScreen();
                int x = hint.Text.IndexOf(apply ? "apply" : "cancel", StringComparison.Ordinal);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new System.Drawing.Point(frame.X + x, frame.Y) });
                Assert.Empty(window.View.SubViews.OfType<SourceEditor>());
                Assert.Equal(apply ? "after" : "before", window.Editor.Buffer.Text);
            });
    }

    [Fact]
    public void Fragment_edits_only_the_selected_block_and_undoes_it()
    {
        const string original = "Before.\n\n**middle** text.\n\nAfter.\n";
        const string changed = "Before.\n\n_edited_ text.\n\nAfter.\n";
        Run(Opened("notes.md", original), 80, 15,
            (_, window) => window.View.PlaceCaret(Index(original, "middle"), null),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "Edit block source";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
                var field = window.View.SubViews.OfType<SourceEditor>().Single();
                Assert.Equal("**middle** text.", field.Buffer.Text);
                field.Text = "_edited_ text.";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter.WithCtrl);
                Assert.Equal(changed, window.Editor.Buffer.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(original, window.Editor.Buffer.Text);
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fragment_edits_link_in_later_block_as_one_undo_step_or_cancels(bool cancel)
    {
        const string original = "First paragraph.\n\nSee [label](old \"title\") here.\n\nLast paragraph.\n";
        const string changed = "First paragraph.\n\nSee [new](url \"new title\") here.\n\nLast paragraph.\n";
        Run(Opened("notes.md", original), 80, 15,
            (_, window) => window.View.PlaceCaret(Index(original, "label"), null),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "Edit link";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
                var field = window.View.SubViews.OfType<SourceEditor>().Single();
                Assert.Equal("[label](old \"title\")", field.Buffer.Text);
                field.Text = "[new](url \"new title\")";
                app.Keyboard.RaiseKeyDownEvent(cancel ? Key.Esc : Key.Enter.WithCtrl);
                Assert.Equal(cancel ? original : changed, window.Editor.Buffer.Text);
                if (!cancel)
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                    Assert.Equal(original, window.Editor.Buffer.Text);
                }
            });
    }
}
