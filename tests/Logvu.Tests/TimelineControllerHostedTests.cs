using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Core.Store;
using Logvu.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Logvu.Tests;

/// <summary>
/// The timeline as a tab of a host: Ctrl+Q and Ctrl+O go to the host, F4's reload ends the controller with its filter, and the store starts
/// paused and follows the tab's activation. The host is a fake, and the updates are posted to a queue the test pumps.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TimelineControllerHostedTests : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly LogSet _set = new(5);
    private readonly IApplication _app;
    private readonly FakeHost _host;
    private readonly PostQueue _posted = new();
    private readonly LogStore _store;
    private readonly TimelineController _controller;
    private int _pickers;
    private int _done;
    private int _reloads;
    private bool _saved;
    private bool _disposed;

    public TimelineControllerHostedTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _host = new FakeHost(_app);
        _store = new LogStore(_set.Config);
        _controller = new TimelineController(
            _app,
            _store,
            new LogStoreDetailSource(_store),
            _set.Config,
            _posted.Post,
            pickSet: PickSet,
            editFile: EditFile,
            reload: Reload,
            host: _host,
            done: () => _done++);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _controller.Dispose();
            _set.Dispose();
            _app.Dispose();
        }
    }

    [Fact]
    public async Task A_hosted_store_starts_paused_and_reads_nothing_until_the_tab_is_activated()
    {
        _controller.Start();
        await Task.Delay(Quiet);
        Assert.Empty((await _store.ReadNewestAsync(100, null, null, CancellationToken.None)).Rows);

        _controller.Activate();

        await WaitUntil(async () => (await _store.ReadNewestAsync(100, null, null, CancellationToken.None)).Rows.Count > 0, "the rows");
    }

    [Fact]
    public async Task A_hidden_tab_reads_nothing_and_its_activation_catches_up_with_what_was_appended()
    {
        _controller.Start();
        _controller.Activate();
        await WaitUntil(async () => (await Newest()).Count == 5, "the five events");

        _controller.Deactivate();
        _set.Append(5);
        await Task.Delay(Quiet);
        Assert.Equal(5, (await Newest()).Count);

        _controller.Activate();
        await WaitUntil(async () => (await Newest()).Count == 6, "the appended event");
    }

    [Fact]
    public async Task An_update_posted_before_the_dispose_is_not_applied_after_it()
    {
        _controller.Start();
        _controller.Activate();
        await WaitUntil(async () => _posted.Posted > 0, "an update to be posted");

        _controller.Dispose();
        _posted.Pump();

        Assert.Empty(_controller.Model.VisibleRows);
    }

    [Fact]
    public void Ctrl_Q_quits_the_host_and_Ctrl_O_browses_and_neither_opens_a_picker()
    {
        _controller.Start();

        Assert.True(_controller.Window.NewKeyDownEvent(Key.Q.WithCtrl));
        Assert.True(_controller.Window.NewKeyDownEvent(Key.O.WithCtrl));

        Assert.Equal(1, _host.Quits);
        Assert.Equal(1, _host.Browses);
        Assert.Equal(0, _pickers);
    }

    [Fact]
    public void The_hint_and_the_palette_say_browse_files_when_hosted()
    {
        _controller.Start();

        Assert.Contains("^O Browse", _controller.StatusHints, StringComparison.Ordinal);
        Assert.DoesNotContain("^O Open", _controller.StatusHints, StringComparison.Ordinal);
    }

    [Fact]
    public void F4_reloads_and_ends_the_controller_through_done_with_the_filter_carried_and_without_stopping_the_application()
    {
        _controller.Start();
        _saved = true;

        Assert.True(_controller.Window.NewKeyDownEvent(Key.F4));

        Assert.Equal(1, _reloads);
        Assert.Equal(1, _done);
        Assert.Same(_set.Config, _controller.SwitchTo);
        Assert.NotNull(_controller.SwitchFilter);
        Assert.Equal(0, _host.Quits);
    }

    [Fact]
    public void A_cancelled_reload_keeps_the_controller_running_without_calling_done()
    {
        _controller.Start();
        _saved = false;

        Assert.True(_controller.Window.NewKeyDownEvent(Key.F4));

        Assert.Equal(0, _reloads);
        Assert.Equal(0, _done);
        Assert.Null(_controller.SwitchTo);
    }

    private async Task<IReadOnlyList<EventRow>> Newest() => (await _store.ReadNewestAsync(100, null, null, CancellationToken.None)).Rows;

    private (TimelineController.PickOutcome Outcome, LogvuConfig? Config) PickSet()
    {
        _pickers++;
        return (TimelineController.PickOutcome.Back, null);
    }

    private HostedEditResult EditFile(IApplication app, string path, HostedEditorOptions options) => new(_saved);

    private (LogvuConfig? Value, string? Error) Reload(string path)
    {
        _reloads++;
        return (_set.Config, null);
    }

    private static async Task WaitUntil(Func<Task<bool>> condition, string because)
    {
        DateTime deadline = DateTime.UtcNow + Bound;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for {because}.");
            }

            await Task.Delay(10);
        }
    }
}
