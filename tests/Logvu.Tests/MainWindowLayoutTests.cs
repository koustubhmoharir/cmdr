using Logvu.Core.Store;
using Logvu.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Logvu.Tests;

/// <summary>
/// The window's rows as drawn: the timeline's header on the first row, the message line (the status, and the right part) above the key hints on
/// the last row, and the search bar above the message line while a search is open, which takes a row from the content.
/// </summary>
[Collection("Terminal GUI")]
public sealed class MainWindowLayoutTests : IDisposable
{
    private const int Width = 120;
    private const int Height = 10;

    private readonly LogSet _set = new(100);
    private readonly IApplication _app;
    private readonly LogStore _store;
    private readonly HeldDetailSource _details;
    private readonly PostQueue _posted = new();
    private readonly TimelineController _controller;
    private readonly List<string> _written = [];
    private bool _disposed;

    public MainWindowLayoutTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _store = new LogStore(_set.Config);
        _details = new HeldDetailSource(new LogStoreDetailSource(_store));
        _controller = new TimelineController(_app, _store, _details, _set.Config, new FakeEditorHost(_app), _posted.Post);
        _controller.WriteRaw = _written.Add;
        _controller.Start();
        _controller.Activate();
        _posted.PumpUntil(() => _controller.Model.VisibleRows.Count > 0, "the first rows");
    }

    [Fact]
    public void The_status_is_on_the_message_line_above_the_key_hints_and_the_day_and_file_on_its_right()
    {
        TerminalScreen screen = Run()[0];

        Assert.Equal(_controller.StatusLeft, LeftPart(screen.Text(Height - 2), _controller.StatusRight));
        Assert.Equal("app.log  2026-11-18", _controller.StatusRight);
        Assert.EndsWith(_controller.StatusRight, screen.Text(Height - 2), StringComparison.Ordinal);
        Assert.StartsWith(_controller.StatusHints, screen.Text(Height - 1), StringComparison.Ordinal);
        Assert.EndsWith(LogvuHints.Right.Text, screen.Text(Height - 1), StringComparison.Ordinal);
        Assert.StartsWith("f Filter", screen.Text(Height - 1), StringComparison.Ordinal);
    }

    [Fact]
    public void The_timeline_header_is_on_the_first_row_and_the_rows_fill_the_rows_above_the_message_line()
    {
        // The first step loads the rows for the laid-out height; the newest event is on the last row above the message line.
        TerminalScreen screen = Run(() => _posted.PumpUntil(() => _controller.Model.VisibleRows.Count == Height - 3, "the rows"))[^1];

        Assert.Contains("Message", screen.Text(0), StringComparison.Ordinal);
        Assert.Contains("Level", screen.Text(0), StringComparison.Ordinal);
        Assert.Contains("r99", screen.Text(Height - 3), StringComparison.Ordinal);
        Assert.Equal(Height - 2, _controller.Timeline.Viewport.Height);
    }

    [Fact]
    public void The_message_line_and_the_hints_are_drawn_on_the_bar_colours_and_the_hint_labels_as_buttons()
    {
        TerminalScreen screen = Run()[0];

        Assert.Equal(BarColors.Background, screen.Cells[Height - 2][0].Attribute.Background);
        Assert.Equal(BarColors.Text, screen.Cells[Height - 2][0].Attribute.Foreground);
        // The last cell is the end of ^Q Quit, which is a click target (the right part of the hints), so it is drawn as a button.
        Assert.Equal(HintColors.Dark.Background, screen.Cells[Height - 1][119].Attribute.Background);
        Assert.Equal(HintColors.Dark.Background, screen.Cells[Height - 1][0].Attribute.Background);
        Assert.Equal(HintColors.Dark.Key, screen.Cells[Height - 1][0].Attribute.Foreground);
        Assert.Equal(HintColors.Dark.Text, screen.Cells[Height - 1][119].Attribute.Foreground);
    }

    [Fact]
    public void With_the_search_bar_open_it_is_on_the_row_above_the_hints_and_the_content_shrinks_by_one()
    {
        List<TerminalScreen> screens = Run(
            () => _controller.Window.NewKeyDownEvent(Key.F.WithCtrl),
            () => _posted.Pump());

        TerminalScreen open = screens[1];

        Assert.StartsWith("Find:", open.Text(Height - 3), StringComparison.Ordinal);
        Assert.Equal(_controller.StatusLeft, LeftPart(open.Text(Height - 2), _controller.StatusRight));
        Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", open.Text(Height - 1), StringComparison.Ordinal);
        Assert.Contains("Message", open.Text(0), StringComparison.Ordinal);
        Assert.Equal(Height - 3, _controller.Timeline.Viewport.Height);
    }

    [Fact]
    public void Ctrl_F_shows_the_search_keys_on_the_hints_row_and_Enter_brings_the_timeline_hints_back()
    {
        List<TerminalScreen> screens = Run(
            () => _controller.Window.NewKeyDownEvent(Key.F.WithCtrl),
            () => _posted.Pump(),
            () => _controller.Window.NewKeyDownEvent(Key.Enter),
            () => _posted.Pump());

        Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", screens[1].Text(Height - 1), StringComparison.Ordinal);
        Assert.Equal(screens[0].Text(Height - 1), screens[^1].Text(Height - 1));
    }

    [Fact]
    public void A_notice_is_shown_on_the_message_line_and_not_on_the_key_hints()
    {
        _details.Hold = false;

        List<TerminalScreen> screens = Run(
            () => _controller.Timeline.HandleKey(Key.C),
            () => _posted.PumpUntil(() => _controller.StatusLeft.Contains("Copied", StringComparison.Ordinal), "the copy"));

        TerminalScreen copied = screens[^1];
        Assert.Contains("Copied", copied.Text(Height - 2), StringComparison.Ordinal);
        Assert.DoesNotContain("Copied", copied.Text(Height - 1), StringComparison.Ordinal);
        Assert.StartsWith(_controller.StatusHints, copied.Text(Height - 1), StringComparison.Ordinal);
    }

    [Fact]
    public void The_detail_shows_its_status_on_the_message_line_and_its_hints_on_the_last_row()
    {
        _details.Hold = false;

        List<TerminalScreen> screens = Run(
            () => _controller.Timeline.HandleKey(Key.Enter),
            () => _posted.PumpUntil(() => _controller.Detail!.Document is not null, "the detail"));

        TerminalScreen detail = screens[^1];
        Assert.Equal("DETAIL", LeftPart(detail.Text(Height - 2), "app.log"));
        Assert.EndsWith("app.log", detail.Text(Height - 2), StringComparison.Ordinal);
        Assert.StartsWith("f Filter on value", detail.Text(Height - 1), StringComparison.Ordinal);
        Assert.Equal(Height - 2, _controller.Detail!.Viewport.Height);
    }

    /// <summary>
    /// The left part of a message line's row, cut where its right part starts: the right part is the end of the row, and the left part is what
    /// comes before it, without the padding.
    /// </summary>
    /// <param name="row">The row's text, with its trailing spaces trimmed.</param>
    /// <param name="right">The right part, or empty for none.</param>
    private static string LeftPart(string row, string right)
    {
        Assert.EndsWith(right, row, StringComparison.Ordinal);
        return row[..(row.Length - right.Length)].TrimEnd();
    }

    /// <summary>Runs the controller's window at the test size, with the steps after the first draw, and returns the screens.</summary>
    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _controller.Window, Width, Height, steps);

    /// <inheritdoc/>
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
}
