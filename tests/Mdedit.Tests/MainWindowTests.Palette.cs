using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Mdedit.Tests;

/// <summary>
/// The command palette of the window: Ctrl+F1 opens it in both modes, listing the commands of the mode; the command chosen runs as its key does;
/// Esc changes nothing; the hints row shows the palette's key before the quit key; and a click on that hint opens the palette. The palette is
/// answered by <see cref="WatchPalette"/>, and <see cref="DialogWatch"/> fails a test whose palette does not open.
/// </summary>
public sealed partial class MainWindowTests
{
    // A document with a heading and a paragraph, and no link or table.
    private const string PaletteNotes = "# Notes\n\nSome text.\n";

    // The hints row of the 80-column window, and the right part the window shows at its right edge.
    private const int PaletteHintsRow = 11;
    private const string PaletteRight = "^F1 Commands  ^Q Quit";

    [Fact]
    public void Reading_width_starts_at_100_and_Unlimited_reflows_the_rendered_paragraph()
    {
        var file = Opened("wide.md", new string('a', 112) + " END");
        var session = Run(file, 150, 12, (app, window) =>
        {
            using var width = new DialogWatch(app, "reading width", view => view.Title == "Reading width", view =>
            {
                var dialog = Assert.IsAssignableFrom<FilterListDialog>(view);
                Assert.Equal(1, dialog.List.SelectedItem);
                app.Keyboard.RaiseKeyDownEvent(Key.End);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            }, null);
            using var palette = WatchPalette(app, dialog =>
            {
                dialog.Filter.Text = "reading width";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            window.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
            width.Finish();
            Assert.Null(ReadingPreferences.For(app).ReadingWidth);
        });
        Assert.DoesNotContain("END", session.Screens[0].Text(0));
        Assert.Contains("END", session.Screens[^1].Text(0));
    }

    [Fact]
    public void Ctrl_F1_in_view_mode_opens_the_palette_titled_Commands_listing_the_view_commands()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);
        string? title = null;
        List<string> labels = [];

        Run(
            file,
            80,
            12,
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    title = dialog.Title;
                    labels.AddRange(dialog.Rows.Select(row => row.Label));
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.Equal(string.Empty, title);
        Assert.Equal(MdeditHints.ViewCommands(onLink: false, inTable: false).Count + 3, labels.Count);
        Assert.Contains(labels, label => label.StartsWith("Edit block source", StringComparison.Ordinal));
        Assert.StartsWith("Edit source", labels[0], StringComparison.Ordinal);
        Assert.EndsWith("Alt+E", labels[0], StringComparison.Ordinal);
        Assert.Contains(labels, label => label.StartsWith("Line numbers", StringComparison.Ordinal) && label.EndsWith("Alt+L", StringComparison.Ordinal));
    }

    [Fact]
    public void Ctrl_F1_in_edit_mode_opens_the_palette_listing_the_edit_commands()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);
        List<string> labels = [];

        Run(
            file,
            80,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog => labels.AddRange(dialog.Rows.Select(row => row.Label)));
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.Equal(MdeditHints.EditCommands().Count + 1, labels.Count);
        Assert.Contains(labels, label => label.StartsWith("Word wrap", StringComparison.Ordinal) && label.EndsWith("Alt+W", StringComparison.Ordinal));
    }

    [Fact]
    public void Ctrl_F1_with_the_search_field_focused_moves_the_focus_to_the_view_and_lists_its_commands()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);
        bool viewFocusWhileOpen = false;
        List<string> labels = [];

        Run(
            file,
            80,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "abc"),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    viewFocusWhileOpen = window.View.HasFocus;
                    labels.AddRange(dialog.Rows.Select(row => row.Label));
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.True(viewFocusWhileOpen);
        Assert.Contains(labels, label => label.StartsWith("Line numbers", StringComparison.Ordinal));
    }

    [Fact]
    public void Choosing_Line_numbers_from_the_palette_opened_in_the_search_field_types_nothing_into_the_field()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);
        Session session = Run(
            file,
            80,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "abc"),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "line numbers";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.StartsWith("1 ▾ Notes", session.Screens[^1].Text(1), StringComparison.Ordinal);
        Assert.Equal("abc", session.Window.Search.Bar.Query.Text);
        Assert.True(session.Window.Search.IsOpen);
    }

    [Fact]
    public void Esc_in_the_palette_opened_from_the_search_field_gives_the_focus_back_to_the_field()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);

        // The focus is read in the step after the palette's, so that it is the state of the window's loop and not of its teardown.
        bool fieldFocus = false;
        string? text = null;

        Session session = Run(
            file,
            80,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "abc"),
            (app, window) =>
            {
                using var palette = WatchPalette(app, _ => { });
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            },
            (_, window) =>
            {
                fieldFocus = window.Search.Bar.HasFieldFocus;
                text = window.Search.Bar.Query.Text;
            });

        Assert.True(fieldFocus);
        Assert.Equal("abc", text);
        Assert.True(session.Window.Search.IsOpen);
    }

    [Fact]
    public void Choosing_Line_numbers_in_the_palette_toggles_the_gutter_as_Alt_L_does()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);

        Session viaKey = Run(file, 40, 12, (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey));
        Session viaPalette = Run(
            file,
            40,
            12,
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "line numbers";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.StartsWith("1 ▾ Notes", viaPalette.Screens[^1].Text(0), StringComparison.Ordinal);
        Assert.Equal(viaKey.Screens[^1].Text(0), viaPalette.Screens[^1].Text(0));
    }

    [Fact]
    public void Choosing_Edit_source_in_the_palette_switches_to_edit_mode()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);

        Session session = Run(
            file,
            80,
            12,
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog =>
                {
                    dialog.Filter.Text = "edit source";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.True(session.Window.InEditMode);
    }

    [Fact]
    public void Esc_in_the_palette_changes_neither_the_mode_nor_the_caret()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);
        int caret = PaletteNotes.IndexOf("Some", StringComparison.Ordinal);

        Session session = Run(
            file,
            80,
            12,
            (_, window) => window.View.PlaceCaret(caret, null),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog => app.Keyboard.RaiseKeyDownEvent(Key.Esc));
                window.NewKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.False(session.Window.InEditMode);
        Assert.Equal(caret, session.Window.View.CursorOffset);
    }

    [Fact]
    public void The_hints_row_shows_the_palette_key_before_the_quit_key_at_the_right_edge()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);

        TerminalScreen screen = Run(file, 80, 12).Screens[0];

        Assert.EndsWith(PaletteRight, screen.Text(PaletteHintsRow).TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_click_on_the_palette_hint_opens_the_palette()
    {
        OpenedFile file = Opened("notes.md", PaletteNotes);
        bool opened = false;

        Run(
            file,
            80,
            12,
            (app, window) =>
            {
                using var palette = WatchPalette(app, _ => opened = true);

                // The right part starts at column 59 of the 80-column row, so column 60 is on the palette's key.
                window.Hints.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonClicked, Position = new(80 - PaletteRight.Length + 1, 0) });
                palette.Finish();
            });

        Assert.True(opened);
    }

    // Watches for the command palette. While it is open, the action runs. Then Esc closes it, unless the action has already closed it.
    private static DialogWatch WatchPalette(IApplication app, Action<CommandPaletteDialog> action) =>
        new(app, "the command palette", view => view is CommandPaletteDialog, view =>
        {
            var dialog = (CommandPaletteDialog)view;
            try
            {
                action(dialog);
            }
            finally
            {
                if (app.TopRunnableView == dialog)
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                }

                if (app.TopRunnableView == dialog)
                {
                    app.RequestStop(dialog);
                }
            }
        }, null);
}
