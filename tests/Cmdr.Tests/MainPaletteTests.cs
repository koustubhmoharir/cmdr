using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cmdr.Tests;

/// <summary>
/// The command palette in the main window, through the application loop: Ctrl+F1 opens it, with no title, with the commands of the focused
/// pane and row, a chosen command runs as its key does, Esc changes nothing, and the hints row ends with the palette's key and the quit key.
/// The palette is answered by <see cref="PaletteWatch"/>, which closes it and fails the test when it does not open or is left open.
/// </summary>
[Collection("Terminal GUI")]
public sealed class MainPaletteTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int Width = 120;
    private const int Height = 30;

    [Fact]
    public void Ctrl_F1_opens_the_palette_titled_Commands_with_the_run_commands_of_a_command_row()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        string? title = null;
        string drawn = string.Empty;

        Run(app, controller, () =>
        {
            using var watch = new PaletteWatch(app, (dialog, text) =>
            {
                title = dialog.Title;
                drawn = text();
            });
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Equal(string.Empty, title);
        Assert.Contains("Stop", drawn, StringComparison.Ordinal);
        Assert.Contains("Restart", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("New command", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_in_edit_mode_on_a_command_row_lists_New_command()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        string drawn = string.Empty;

        Run(app, controller, () =>
        {
            using var watch = new PaletteWatch(app, (_, text) => drawn = text());
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Contains("New command", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Stop", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_from_the_info_pane_lists_the_shown_command_keys()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<DetailsView>(controller, "_details").SetFocus();
        string drawn = string.Empty;

        Run(app, controller, () =>
        {
            using var watch = new PaletteWatch(app, (_, text) => drawn = text());
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Contains("Toggle log", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Mark all", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_with_the_search_field_focused_moves_the_focus_to_the_pane_and_lists_its_commands()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        SearchBar bar = OpenSearchWithText(controller, "abc");
        string drawn = string.Empty;
        bool listHadFocus = false;

        Run(app, controller, () =>
        {
            using var watch = new PaletteWatch(app, (_, text) =>
            {
                listHadFocus = !bar.HasFieldFocus;
                drawn = text();
            });
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.True(listHadFocus);
        Assert.Contains("Stop", drawn, StringComparison.Ordinal);
        Assert.Contains("Restart", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_a_plain_key_command_from_the_palette_opened_in_the_search_field_types_nothing_into_the_field()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        SearchBar bar = OpenSearchWithText(controller, "abc");

        Run(app, controller, () => ChooseInPalette(app, "Maximize output"));

        Assert.Equal("abc", bar.Query.Text);
        Assert.True(bar.Visible);
    }

    [Fact]
    public void Esc_in_the_palette_opened_from_the_search_field_gives_the_focus_back_to_the_field()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        SearchBar bar = OpenSearchWithText(controller, "abc");

        Run(app, controller, () =>
        {
            using var watch = new PaletteWatch(app, (_, _) => { });
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.True(bar.HasFieldFocus);
        Assert.Equal("abc", bar.Query.Text);
        Assert.True(bar.Visible);
    }

    [Fact]
    public void Choosing_Edit_mode_switches_to_edit_mode()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();

        Run(app, controller, () => ChooseInPalette(app, "edit mode"));

        Assert.Equal(SessionMode.Edit, temp.Session.Mode);
    }

    [Fact]
    public void Choosing_Toggle_fold_on_a_group_row_folds_the_group()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        GroupEntry group = Group(temp);
        Focus(controller, group);
        Field<CommandListView>(controller, "_list").SetFocus();
        var collapsed = Field<HashSet<object>>(controller, "_collapsed");
        Assert.DoesNotContain(group, collapsed);

        Run(app, controller, () => ChooseInPalette(app, "toggle fold"));

        Assert.Contains(group, collapsed);
    }

    [Fact]
    public void The_keys_the_palette_raises_on_a_command_row_are_taken_by_the_window_as_key_presses_are()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        Selection selection = Field<Selection>(controller, "_selection");

        // Mark (Space) marks the row the palette was opened on; the others are taken by the list or the window.
        Assert.True(controller.OnListKey(Key.Space));
        Assert.Single(selection.Marked);
        Assert.True(controller.OnListKey(Key.A.WithCtrl));
        Assert.True(controller.OnListKey(Key.Delete));
        Assert.True(controller.OnGlobalKey((Key)'+'));
        Assert.True(controller.OnGlobalKey(Key.F3));
        Assert.True(controller.OnListKey(Key.Tab));
        Assert.True(controller.OnListKey(Key.Tab.WithShift));
    }

    [Fact]
    public void The_fold_key_the_palette_raises_on_a_group_row_is_taken_by_the_list()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        GroupEntry group = Group(temp);
        Focus(controller, group);
        Field<CommandListView>(controller, "_list").SetFocus();
        var collapsed = Field<HashSet<object>>(controller, "_collapsed");

        Assert.True(controller.OnListKey((Key)'z'));

        Assert.Contains(group, collapsed);
    }

    [Fact]
    public void Esc_in_the_palette_changes_neither_the_mode_nor_the_message_nor_the_hints()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();
        string barBefore = Bar(controller);

        Run(app, controller, () =>
        {
            using var watch = new PaletteWatch(app, (_, _) => { });
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Equal(SessionMode.Run, temp.Session.Mode);
        Assert.Null(Message(controller));
        Assert.Equal(barBefore, Bar(controller));
    }

    [Fact]
    public void The_hints_row_ends_with_the_palette_key_and_the_quit_key()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var controller = Build(app, temp);
        Focus(controller, temp.Session.AllEntries.First());
        Field<CommandListView>(controller, "_list").SetFocus();

        Assert.EndsWith("F4 Edit config  ^F1 Commands  ^Q Quit", Bar(controller), StringComparison.Ordinal);
    }

    /// <summary>Runs the controller's window in the application's loop, with the steps run in order on its thread, each followed by a draw.</summary>
    private static void Run(IApplication app, MainController controller, params Action[] steps)
    {
        controller.Window.X = 0;
        controller.Window.Y = 0;
        controller.Window.Width = Width;
        controller.Window.Height = Height;
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                foreach (Action step in steps)
                {
                    step();
                    app.LayoutAndDraw();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                app.RequestStop(controller.Window);
            }

            return false;
        });
        app.Run(controller.Window);

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Opens the palette, types <paramref name="filter"/> into it and chooses the first command, as the user does.</summary>
    private static void ChooseInPalette(IApplication app, string filter)
    {
        using var watch = new PaletteWatch(app, (dialog, _) =>
        {
            FindTextField(dialog)!.Text = filter;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });
        app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
        watch.Finish();
    }

    /// <summary>Opens the search bar from the list as '/' does, puts <paramref name="text"/> in its field, and returns the bar with the field focused.</summary>
    private static SearchBar OpenSearchWithText(MainController controller, string text)
    {
        Assert.True(controller.OnListKey((Key)'/'));
        SearchBar bar = Field<SearchBar>(controller, "_searchBar");
        bar.SetQuery(new SearchQuery(text, CaseSensitive: false, WholeWord: false, Regex: false));
        Assert.True(bar.HasFieldFocus);
        return bar;
    }

    private static MainController Build(IApplication app, TempSession temp)
    {
        app.Driver!.SetScreenSize(Width, Height);
        var controller = new MainController(app, temp.Session, new FakeEditorHost(app));
        controller.Build();
        controller.Activate();
        return controller;
    }

    private static GroupEntry Group(TempSession temp) => temp.Session.BuildRows().OfType<GroupRow>().First().Group;

    /// <summary>Points the panes at the row of the entry or group, as the list's focus does.</summary>
    private static void Focus(MainController controller, object key) =>
        typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(controller, new[] { key });

    /// <summary>The left and right parts of the bar, as the status line shows them, with the separator between them.</summary>
    private static string Bar(MainController controller)
    {
        HintsLine status = Field<HintsLine>(controller, "_hints");
        return status.Shown.Text + KeyHints.Separator + status.ShownRight.Text;
    }

    /// <summary>The transient message in the status line, or null when none is shown.</summary>
    private static string? Message(MainController controller) =>
        (string?)typeof(MainController).GetField("_message", Members)!.GetValue(controller);

    private static T Field<T>(MainController controller, string name) =>
        (T)typeof(MainController).GetField(name, Members)!.GetValue(controller)!;

    /// <summary>The first text field under the view, the palette's filter field.</summary>
    private static TextField? FindTextField(View view)
    {
        foreach (View child in view.SubViews)
        {
            if (child is TextField field)
            {
                return field;
            }

            if (FindTextField(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>
    /// Watches for the command palette. When it opens, the action runs with the dialog and a reader of the drawn text, and then Esc closes
    /// it, unless the action has closed it already. <see cref="Finish"/> stops the watch, rethrows what the action failed with, and fails the
    /// test when the palette did not open or is still open.
    /// </summary>
    private sealed class PaletteWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;
        private bool _opened;

        /// <summary>True once the palette has opened under the watch.</summary>
        public bool Opened => _opened;
        private ExceptionDispatchInfo? _failure;

        public PaletteWatch(IApplication app, Action<Dialog<int?>, Func<string>> whileOpen)
        {
            _app = app;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (_opened || app.TopRunnableView is not CommandPaletteDialog dialog)
                {
                    return true;
                }

                _opened = true;
                try
                {
                    whileOpen(dialog, () => DrawnText(app));
                }
                catch (Exception ex)
                {
                    _failure = ExceptionDispatchInfo.Capture(ex);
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

                return false;
            });
        }

        /// <summary>Stops the watch, rethrows what the action failed with, and asserts that the palette opened and is closed.</summary>
        public void Finish()
        {
            Dispose();
            _failure?.Throw();
            Assert.True(_opened, "the command palette did not open");
            Assert.False(_app.TopRunnableView is CommandPaletteDialog, "the command palette was left open");
        }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }

        // The text the driver draws, row by row, after a layout and a draw.
        private static string DrawnText(IApplication app)
        {
            app.LayoutAndDraw();
            var driver = app.Driver!;
            var text = new StringBuilder();
            for (int r = 0; r < Height; r++)
            {
                for (int c = 0; c < Width; c++)
                {
                    text.Append(driver.Contents![r, c].Grapheme);
                }

                text.Append('\n');
            }

            return text.ToString();
        }
    }
}
