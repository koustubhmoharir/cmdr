using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests;

/// <summary>
/// The command palette through its dialog: typing filters the commands, Enter, Down and Esc choose or cancel, Ctrl+P closes it, and a chosen
/// command's key is raised once the palette has closed. The palette runs under a watch that answers it while it is open, and closes it after a
/// while when the steps leave it open, so that a failing test does not hang.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CommandPaletteTests
{
    private static readonly PaletteCommand Next = new("Find next", Key.F3, "F3");
    private static readonly PaletteCommand Save = new("Save", Key.S.WithCtrl, "^S");
    private static readonly PaletteCommand Previous = new("Find previous", Key.F3.WithShift, "⇧F3");
    private static readonly PaletteCommand Zoom = new("Zoom", Key.Z.WithAlt, "Alt+Z");
    private static readonly PaletteCommand[] Commands = [Next, Save, Previous, Zoom];

    [Fact]
    public void Typing_filters_the_commands_to_the_matching_rows()
    {
        List<int> afterFind = [];
        List<int> afterMore = [];

        Run(Commands, (app, dialog) =>
        {
            dialog.Filter.Text = "find";
            afterFind.AddRange(dialog.Rows.Select(row => row.Item));
            dialog.Filter.Text = "find prev";
            afterMore.AddRange(dialog.Rows.Select(row => row.Item));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.Equal([0, 2], afterFind);
        Assert.Equal([2], afterMore);
    }

    [Fact]
    public void Enter_runs_the_key_of_the_first_command_after_the_palette_closes()
    {
        var keys = new List<Key>();

        bool shown = Run(Commands, (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Enter), keys);

        Assert.True(shown);
        Assert.Equal(Next.Key, keys[^1]);
    }

    [Fact]
    public void Down_then_Enter_runs_the_second_command()
    {
        var keys = new List<Key>();

        bool shown = Run(Commands, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, keys);

        Assert.True(shown);
        Assert.Equal(Save.Key, keys[^1]);
    }

    [Fact]
    public void Enter_after_a_filter_runs_the_command_the_filter_leaves_selected()
    {
        var keys = new List<Key>();

        bool shown = Run(Commands, (app, dialog) =>
        {
            dialog.Filter.Text = "zoom";
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, keys);

        Assert.True(shown);
        Assert.Equal(Zoom.Key, keys[^1]);
    }

    [Fact]
    public void Esc_closes_the_palette_runs_nothing_and_returns_false()
    {
        var keys = new List<Key>();

        bool shown = Run(Commands, (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc), keys);

        Assert.False(shown);
        Assert.DoesNotContain(Next.Key, keys);
        Assert.DoesNotContain(Save.Key, keys);
    }

    [Fact]
    public void Ctrl_P_closes_the_palette_with_the_field_focused()
    {
        var keys = new List<Key>();

        bool shown = Run(Commands, (app, _) => app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey), keys);

        Assert.False(shown);
        Assert.DoesNotContain(Next.Key, keys);
    }

    [Fact]
    public void Ctrl_P_closes_the_palette_with_the_list_focused()
    {
        var keys = new List<Key>();

        bool shown = Run(Commands, (app, dialog) =>
        {
            dialog.List.SetFocus();
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
        }, keys);

        Assert.False(shown);
        Assert.DoesNotContain(Next.Key, keys);
    }

    [Fact]
    public void Enter_with_no_match_does_nothing_and_the_palette_stays_open()
    {
        var keys = new List<Key>();
        bool stillOpen = false;

        bool shown = Run(Commands, (app, dialog) =>
        {
            dialog.Filter.Text = "zzz";
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            stillOpen = app.TopRunnableView == dialog;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, keys);

        Assert.True(stillOpen, "the palette closed on Enter with no command selected");
        Assert.False(shown);
        Assert.DoesNotContain(Next.Key, keys);
    }

    [Fact]
    public void An_empty_command_list_shows_nothing_and_returns_false()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");

        Assert.False(CommandPalette.Show(app, []));
        Assert.Null(app.TopRunnableView);
    }

    [Fact]
    public void The_palette_is_opened_with_Ctrl_P_and_hinted_as_such()
    {
        Assert.Equal(Key.P.WithCtrl, CommandPalette.OpenKey);
        Assert.Equal("^P Commands", CommandPalette.Hint.Text);
    }

    // Two sections of two commands each, with a heading row before each.
    private static readonly PaletteCommand[] Sectioned =
    [
        Next with { Section = "Item" }, Save with { Section = "Item" }, Previous with { Section = "View" }, Zoom with { Section = "View" },
    ];

    [Fact]
    public void The_selection_skips_the_headings_of_the_sections()
    {
        var selected = new List<int>();

        Run(Sectioned, (app, dialog) =>
        {
            void Press(Key key)
            {
                app.Keyboard.RaiseKeyDownEvent(key);
                selected.Add(dialog.Rows[dialog.List.SelectedItem!.Value].Item);
            }

            selected.Add(dialog.Rows[dialog.List.SelectedItem!.Value].Item);
            Press(Key.CursorUp);
            Press(Key.CursorDown);
            Press(Key.CursorDown);
            Press(Key.CursorUp);
            Press(Key.End);
            Press(Key.Home);
            Press(Key.PageDown);
            Press(Key.PageUp);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.Equal([0, 0, 1, 2, 1, 3, 0, 3, 0], selected);
    }

    [Fact]
    public void A_click_on_a_heading_does_nothing()
    {
        var keys = new List<Key>();
        bool stillOpen = false;

        Run(Sectioned, (app, dialog) =>
        {
            app.LayoutAndDraw();
            int before = dialog.List.SelectedItem!.Value;
            System.Drawing.Rectangle list = dialog.List.FrameToScreen();
            foreach (MouseFlags flags in new[] { MouseFlags.LeftButtonClicked, MouseFlags.LeftButtonDoubleClicked })
            {
                // The fourth row is the second heading.
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(list.X + 3, list.Y + 3) });
            }

            stillOpen = app.TopRunnableView == dialog && dialog.List.SelectedItem == before;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, keys);

        Assert.True(stillOpen);
        Assert.DoesNotContain(Save.Key, keys);
    }

    [Fact]
    public void Enter_after_a_filter_runs_the_command_under_its_heading_and_nothing_when_no_section_is_left()
    {
        var keys = new List<Key>();

        bool shown = Run(Sectioned, (app, dialog) =>
        {
            dialog.Filter.Text = "zzz";
            Assert.Empty(dialog.Rows);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.Same(dialog, app.TopRunnableView);
            dialog.Filter.Text = "zoom";
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, keys);

        Assert.True(shown);
        Assert.Equal(Zoom.Key, keys[^1]);
    }

    // Shows the palette over the commands. The steps run once it is open, against the dialog and the application. A palette that the steps leave
    // open is closed by the watch after a while, and the test fails. Returns what Show returned. The keys the application receives are added to
    // keys, when given.
    private static bool Run(
        IReadOnlyList<PaletteCommand> commands,
        Action<IApplication, CommandPaletteDialog> whileOpen,
        List<Key>? keys = null)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        if (keys is not null)
        {
            app.Keyboard.KeyDown += (_, key) => keys.Add(key);
        }

        bool opened = false;
        bool stoppedByTimeout = false;
        Exception? failure = null;
        var waited = System.Diagnostics.Stopwatch.StartNew();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (opened)
            {
                // The steps never close the palette: it is closed here after a while, so that the test fails rather than waits.
                if (!stoppedByTimeout && waited.Elapsed > TimeSpan.FromSeconds(5) && app.TopRunnableView is CommandPaletteDialog open)
                {
                    stoppedByTimeout = true;
                    app.RequestStop(open);
                }

                return !stoppedByTimeout;
            }

            if (app.TopRunnableView is not CommandPaletteDialog dialog)
            {
                return true;
            }

            opened = true;
            waited.Restart();
            try
            {
                whileOpen(app, dialog);
            }
            catch (Exception ex)
            {
                failure = ex;
                app.RequestStop(dialog);
            }

            return true;
        });

        bool result = CommandPalette.Show(app, commands);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        Assert.True(opened, "the palette did not open");
        Assert.False(stoppedByTimeout, "the steps did not close the palette");
        return result;
    }
}
