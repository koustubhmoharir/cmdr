using Logvu.Core.Store;
using Logvu.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Logvu.Tests;

/// <summary>
/// The message line of the timeline as drawn: a notice is shown in place of the status, and the status comes back after the notice's time; a
/// notice that reports a failure is drawn in the error colour, and another in the text colour. The right part is the file's name and the day.
/// </summary>
[Collection("Terminal GUI")]
public sealed class MessageLineTests : IDisposable
{
    private const int Width = 120;
    private const int Height = 10;

    private readonly LogSet _set = new(100);
    private readonly IApplication _app;
    private readonly LogStore _store;
    private readonly PostQueue _posted = new();
    private readonly TimelineController _controller;
    private bool _disposed;

    public MessageLineTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _store = new LogStore(_set.Config);
        _controller = new TimelineController(
            _app,
            _store,
            new LogStoreDetailSource(_store),
            _set.Config,
            new FakeEditorHost(_app),
            _posted.Post,
            editFile: (_, _, _) => { });
        _controller.Start();
        _controller.Activate();
        _posted.PumpUntil(() => _controller.Model.VisibleRows.Count > 0, "the first rows");
    }

    [Fact]
    public void A_notice_that_reports_a_failure_is_drawn_in_the_error_colour()
    {
        // F4 on a config that no longer exists is a failure, shown as a notice on the message line.
        string name = Path.GetFileName(_set.Config.ConfigPath);
        File.Delete(_set.Config.ConfigPath);

        TerminalScreen screen = Run(() => _controller.Window.NewKeyDownEvent(Key.F4))[^1];

        Assert.Equal($"{name} no longer exists.", _controller.StatusLeft);
        Assert.StartsWith($"{name} no longer exists.", screen.Text(Height - 2), StringComparison.Ordinal);
        Assert.Equal(StatusColors.Error, screen.Cells[Height - 2][0].Attribute.Foreground);
    }

    [Fact]
    public void A_notice_that_reports_no_failure_is_drawn_in_the_text_colour()
    {
        TerminalScreen screen = Run(() => _controller.Window.NewKeyDownEvent((Key)'F'))[^1];

        Assert.Equal(FilterMessages.Cleared, _controller.StatusLeft);
        Assert.StartsWith(FilterMessages.Cleared, screen.Text(Height - 2), StringComparison.Ordinal);
        Assert.Equal(BarColors.Text, screen.Cells[Height - 2][0].Attribute.Foreground);
        Assert.Equal(BarColors.Background, screen.Cells[Height - 2][0].Attribute.Background);
    }

    [Fact]
    public void A_notice_replaces_the_status_until_its_time_is_up_and_then_the_status_comes_back()
    {
        string status = _controller.StatusLeft;
        Assert.NotEqual(FilterMessages.Cleared, status);

        _controller.Window.NewKeyDownEvent((Key)'F');
        Assert.Equal(FilterMessages.Cleared, _controller.StatusLeft);

        // The notice's timeout runs on the application's timers, which are run here once the time is up.
        Thread.Sleep(TimelineController.NoticeShownFor + TimeSpan.FromMilliseconds(500));
        _app.TimedEvents!.RunTimers();

        Assert.Equal(status, _controller.StatusLeft);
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
