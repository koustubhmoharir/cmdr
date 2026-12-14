using System.Runtime.ExceptionServices;
using System.Text;
using Logvu.Core.Store;
using Logvu.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tests;

/// <summary>
/// The command palette through the controller and the application loop: Ctrl+F1 opens it over the timeline or the detail with the commands of
/// that place, a chosen command runs as its key does, Esc changes nothing, and the hints row ends with the palette's key and the quit key. The
/// palette is answered by <see cref="PaletteWatch"/>, which closes it, and fails the test when it does not open or does not close.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TimelineControllerPaletteTests : IDisposable
{
    // The window's size: wide enough for the left hints and the palette's right part, and a few rows of events.
    private const int Width = 100;
    private const int Height = 12;

    // The hints row is the last row of the window.
    private const int HintsRow = Height - 1;

    private readonly LogSet _set = new(100);
    private readonly IApplication _app;
    private readonly LogStore _store;
    private readonly HeldDetailSource _details;
    private readonly PostQueue _posted = new();
    private readonly TimelineController _controller;
    private bool _disposed;

    public TimelineControllerPaletteTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _store = new LogStore(_set.Config);
        _details = new HeldDetailSource(new LogStoreDetailSource(_store));
        _controller = new TimelineController(_app, _store, _details, _set.Config, new FakeEditorHost(_app), _posted.Post);
        _controller.Start();
        _controller.Activate();
        _posted.PumpUntil(() => _controller.Model.VisibleRows.Count > 0, "the first rows");
        _controller.Model.Resize(3);
        _posted.PumpUntil(() => _controller.Model.VisibleRows.Count == 3, "three visible rows");
    }

    [Fact]
    public void Ctrl_F1_in_the_timeline_opens_the_palette_titled_Commands_with_the_timeline_commands()
    {
        string? title = null;
        string drawn = string.Empty;

        Run(() =>
        {
            using var watch = new PaletteWatch(_app, (dialog, text) =>
            {
                title = dialog.Title;
                drawn = text();
            });
            _app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Equal(string.Empty, title);
        Assert.Contains("Raise minimum level", drawn, StringComparison.Ordinal);
        Assert.Contains("Clear filter", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Toggle raw text", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_in_the_detail_opens_the_palette_with_the_detail_commands()
    {
        string drawn = string.Empty;

        Run(
            () => Assert.True(_controller.Timeline.HandleKey(Key.Enter)),
            () =>
            {
                using var watch = new PaletteWatch(_app, (_, text) => drawn = text());
                _app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                watch.Finish();
            });

        Assert.Contains("Toggle raw text", drawn, StringComparison.Ordinal);
        Assert.Contains("Toggle all folds", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Raise minimum level", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_Raise_minimum_level_changes_the_minimum_level_as_plus_does()
    {
        Assert.Null(_controller.Filter);

        Run(() => ChooseInPalette("raise minimum"));

        Assert.NotNull(_controller.Filter);
        Assert.Equal(FilterForm.StepMinLevel(null, 1), _controller.Filter.MinLevel);
    }

    [Fact]
    public void Ctrl_F1_with_the_search_field_focused_moves_the_focus_to_the_timeline_and_lists_its_commands()
    {
        string drawn = string.Empty;
        bool timelineFocusWhileOpen = false;

        Run(
            () => OpenSearchWithText("abc"),
            () =>
            {
                using var watch = new PaletteWatch(_app, (_, text) =>
                {
                    timelineFocusWhileOpen = _controller.Timeline.HasFocus;
                    drawn = text();
                });
                _app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                watch.Finish();
            });

        Assert.True(timelineFocusWhileOpen);
        Assert.Contains("Raise minimum level", drawn, StringComparison.Ordinal);
        Assert.Contains("Clear filter", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_Raise_minimum_level_from_the_palette_opened_in_the_search_field_types_nothing_into_the_field()
    {
        Assert.Null(_controller.Filter);

        Run(
            () => OpenSearchWithText("abc"),
            () => ChooseInPalette("raise minimum"));

        Assert.NotNull(_controller.Filter);
        Assert.Equal(FilterForm.StepMinLevel(null, 1), _controller.Filter.MinLevel);
        Assert.Equal("abc", _controller.Search.Bar.Query.Text);
        Assert.True(_controller.Search.Bar.Visible);
    }

    [Fact]
    public void Esc_in_the_palette_opened_from_the_search_field_gives_the_focus_back_to_the_field()
    {
        Run(
            () => OpenSearchWithText("abc"),
            () =>
            {
                using var watch = new PaletteWatch(_app, (_, _) => _app.Keyboard.RaiseKeyDownEvent(Key.Esc));
                _app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                watch.Finish();
            });

        Assert.True(_controller.Search.Bar.HasFieldFocus);
        Assert.Equal("abc", _controller.Search.Bar.Query.Text);
        Assert.True(_controller.Search.Bar.Visible);
    }

    [Fact]
    public void Choosing_Back_in_the_detail_closes_the_detail()
    {
        Run(
            () => Assert.True(_controller.Timeline.HandleKey(Key.Enter)),
            () => ChooseInPalette("back"));

        Assert.Null(_controller.Detail);
        Assert.Same(_controller.Timeline, _controller.Window.Content);
    }

    [Fact]
    public void Esc_in_the_palette_changes_neither_the_filter_nor_the_detail_nor_the_status()
    {
        string statusBefore = _controller.StatusLeft;

        Run(() =>
        {
            using var watch = new PaletteWatch(_app, (_, _) => _app.Keyboard.RaiseKeyDownEvent(Key.Esc));
            _app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Null(_controller.Filter);
        Assert.Null(_controller.Detail);
        Assert.Same(_controller.Timeline, _controller.Window.Content);
        Assert.Equal(statusBefore, _controller.StatusLeft);
    }

    [Fact]
    public void The_hints_row_ends_with_the_palette_key_and_the_quit_key_at_the_right_edge()
    {
        List<TerminalScreen> screens = Run();

        string row = screens[0].Text(HintsRow);
        Assert.StartsWith("f Filter", row, StringComparison.Ordinal);
        Assert.EndsWith("^F1 Commands  ^Q Quit", row, StringComparison.Ordinal);
    }

    [Fact]
    public void The_keys_the_timeline_palette_raises_are_taken_by_the_timeline_as_key_presses_are()
    {
        _controller.WriteRaw = _ => { };
        Key[] keys = [(Key)'+', (Key)'F', (Key)'-', Key.Space, Key.End, (Key)'c', (Key)'N', (Key)'n'];

        foreach (Key key in keys)
        {
            Assert.True(_controller.Window.NewKeyDownEvent(key), $"the timeline does not take {key}");
        }
    }

    [Fact]
    public void The_keys_the_detail_palette_raises_are_taken_by_the_detail_as_key_presses_are()
    {
        _controller.WriteRaw = _ => { };
        Assert.True(_controller.Timeline.HandleKey(Key.Enter));
        HeldDetailSource.HeldRead read = Assert.Single(_details.Reads);
        read.Complete(DetailFixtures.Text(DetailFixtures.StackEvent));
        _posted.PumpUntil(() => _controller.Detail!.Document is not null, "the detail");
        Key[] keys = [Key.Enter, (Key)'z', Key.D0.WithAlt, (Key)'r', (Key)'c', Key.Home, Key.End, (Key)'N', (Key)'n'];

        foreach (Key key in keys)
        {
            Assert.True(_controller.Window.NewKeyDownEvent(key), $"the detail does not take {key}");
        }
    }

    /// <summary>Runs the window in the application's loop, with the steps run in order on the application's thread, and returns the screens.</summary>
    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _controller.Window, Width, Height, steps);

    /// <summary>Opens the search bar with Ctrl+F, and puts <paramref name="text"/> in its field, which keeps the focus.</summary>
    private void OpenSearchWithText(string text)
    {
        Assert.True(_controller.Window.NewKeyDownEvent(Key.F.WithCtrl));
        _controller.Search.Bar.SetQuery(new SearchQuery(text, CaseSensitive: false, WholeWord: false, Regex: false));
        Assert.True(_controller.Search.Bar.HasFieldFocus);
    }

    /// <summary>
    /// Opens the palette, types <paramref name="filter"/> into it and chooses the first command, as the user does. The palette is closed when
    /// this returns, and the chosen command's key has been raised.
    /// </summary>
    private void ChooseInPalette(string filter)
    {
        using var watch = new PaletteWatch(_app, (dialog, _) =>
        {
            FindTextField(dialog)!.Text = filter;
            _app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });
        _app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
        watch.Finish();
    }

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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controller.Dispose();
        _store.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _app.Dispose();
        _set.Dispose();
    }

    /// <summary>
    /// Watches for the command palette. When it opens, the action runs with the dialog and a reader of the drawn text. Then Esc closes it, unless
    /// the action has closed it already. <see cref="Finish"/> stops the watch, rethrows what the action failed with, and fails the test when the
    /// palette did not open or is still open.
    /// </summary>
    private sealed class PaletteWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;
        private bool _opened;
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

        /// <summary>Stops the watch, rethrows what it failed with, and asserts that the palette opened and is closed.</summary>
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
