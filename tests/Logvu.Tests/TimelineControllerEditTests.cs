using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Core.Filter;
using Logvu.Core.Parsing;
using Logvu.Core.Store;
using Logvu.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Logvu.Tests;

/// <summary>
/// F4 through the controller with fake seams: the editor, the reload of the config after a save, and the error dialog. A save that
/// reloads switches to the config with the active filter and stops the window; a failed or cancelled reload keeps the window running.
/// The next set's controller starts with the carried filter.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TimelineControllerEditTests : IDisposable
{
    private readonly LogSet _set = new(100);
    private readonly LogSet _next = new(5);
    private readonly IApplication _app;
    private readonly LogStore _store;
    private readonly HeldDetailSource _details;
    private readonly PostQueue _posted = new();
    private readonly FakeConfigEditor _editor = new();
    private readonly List<string> _reloads = [];
    private readonly List<(string Title, string Message)> _errors = [];
    private (LogvuConfig? Value, string? Error) _reloadResult;
    private readonly TimelineController _controller;
    private bool _disposed;

    public TimelineControllerEditTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _store = new LogStore(_set.Config);
        _details = new HeldDetailSource(new LogStoreDetailSource(_store));
        // The done callback runs only after a reload, which needs the controller, so the field is assigned by then.
        _controller = new TimelineController(
            _app,
            _store,
            _details,
            _set.Config,
            new FakeEditorHost(_app),
            _posted.Post,
            editFile: _editor.Edit,
            reload: (path, done) => done(Reload(path)),
            showError: (title, message) => _errors.Add((title, message)),
            done: () => _app.RequestStop(_controller!.Window));
        _controller.Start();
        _controller.Activate();
        _posted.PumpUntil(() => _controller.Model.VisibleRows.Count > 0, "the first rows");
        _controller.Model.Resize(3);
        _posted.PumpUntil(() => _controller.Model.VisibleRows.Count == 3, "three visible rows");
    }

    [Fact]
    public void F4_in_the_timeline_gives_the_config_path_and_the_logvu_options_to_the_editor()
    {
        Assert.True(Send(Key.F4));

        Assert.Equal([_set.Config.ConfigPath], _editor.Paths);
        TabConfigEditorOptions options = Assert.Single(_editor.Options);
        Assert.Equal("logvu", options.HostName);
        Assert.Equal("logs", options.BackTo);
        Assert.Equal(Path.GetFileName(_set.Config.ConfigPath), options.FileLabel);
        Assert.Equal(new Uri(LogvuConfig.SchemaUri), options.Schema);
        Assert.IsType<LogvuConfigCheck>(Assert.Single(options.Checks));
    }

    [Fact]
    public void F4_in_the_detail_gives_the_config_to_the_editor_and_the_detail_stays_open()
    {
        Assert.True(_controller.Timeline.HandleKey(Key.Enter));
        Assert.NotNull(_controller.Detail);

        Assert.True(Send(Key.F4));

        Assert.Equal([_set.Config.ConfigPath], _editor.Paths);
        Assert.NotNull(_controller.Detail);
        Assert.Null(_controller.SwitchTo);
    }

    [Fact]
    public void A_config_file_that_no_longer_exists_is_a_notice_and_the_editor_is_not_called()
    {
        string name = Path.GetFileName(_set.Config.ConfigPath);
        File.Delete(_set.Config.ConfigPath);

        Assert.True(Send(Key.F4));

        Assert.Empty(_editor.Paths);
        Assert.Empty(_errors);
        Assert.Contains($"{name} no longer exists.", _controller.StatusLeft, StringComparison.Ordinal);
    }

    [Fact]
    public void An_editor_that_fails_shows_its_error_and_nothing_is_reloaded()
    {
        _editor.Fail = new CfgeditException("the file is locked");

        Assert.True(Send(Key.F4));

        Assert.Equal([("Edit config", "the file is locked")], _errors);
        Assert.Empty(_reloads);
        Assert.Null(_controller.SwitchTo);
    }

    [Fact]
    public void Without_a_save_nothing_is_reloaded_and_nothing_is_shown()
    {
        _editor.Saved = false;
        _reloadResult = (_next.Config, null);

        Assert.False(RunWindow(Key.F4));

        Assert.Single(_editor.Paths);
        Assert.Empty(_reloads);
        Assert.Empty(_errors);
        Assert.Null(_controller.SwitchTo);
    }

    [Fact]
    public void A_save_that_reloads_switches_to_the_config_with_the_active_filter_and_stops_the_window()
    {
        Assert.True(Send((Key)'='));
        EventFilter? filter = _controller.Filter;
        Assert.NotNull(filter);
        _editor.Saved = true;
        _reloadResult = (_next.Config, null);

        Assert.True(RunWindow(Key.F4));

        Assert.Equal([_set.Config.ConfigPath], _reloads);
        Assert.Same(_next.Config, _controller.SwitchTo);
        Assert.Same(filter, _controller.SwitchFilter!.Value.Filter);
        Assert.Empty(_errors);
    }

    [Fact]
    public void A_save_whose_reload_fails_shows_the_error_and_the_window_keeps_running()
    {
        _editor.Saved = true;
        _reloadResult = (null, "Configuration file 'logvu.json': bad field");

        Assert.False(RunWindow(Key.F4));

        Assert.Equal([("Configuration", "Configuration file 'logvu.json': bad field")], _errors);
        Assert.Null(_controller.SwitchTo);
        Assert.Null(_controller.SwitchFilter);
    }

    [Fact]
    public void A_save_whose_reload_is_cancelled_shows_nothing_and_the_window_keeps_running()
    {
        _editor.Saved = true;
        _reloadResult = (null, null);

        Assert.False(RunWindow(Key.F4));

        Assert.Single(_reloads);
        Assert.Empty(_errors);
        Assert.Null(_controller.SwitchTo);
    }

    [Fact]
    public void The_hints_name_F4_edit_config_in_the_timeline_and_in_the_detail()
    {
        Assert.Contains("F4 Edit config", TimelineController.Hints, StringComparison.Ordinal);
        Assert.Contains("F4 Edit config", TimelineController.SelectionHints, StringComparison.Ordinal);
        Assert.Contains("F4 Edit config", TimelineController.DetailHints, StringComparison.Ordinal);
        Assert.Contains("F4 Edit config", TimelineController.DetailSelectionHints, StringComparison.Ordinal);
        Assert.True(TimelineController.Hints.IndexOf("F4 Edit config", StringComparison.Ordinal) < TimelineController.Hints.IndexOf("^O Browse", StringComparison.Ordinal));
        Assert.True(TimelineController.DetailHints.IndexOf("F4 Edit config", StringComparison.Ordinal) < TimelineController.DetailHints.IndexOf("←/Esc Back", StringComparison.Ordinal));
    }

    [Fact]
    public void A_set_started_with_a_carried_filter_has_that_filter_instead_of_the_config_minimum_level()
    {
        var carried = new EventFilter(new FilterSpec(MinLevel: LogLevel.Warn));

        EventFilter? filter = StartedFilter(new TimelineController.CarriedFilter(carried));

        Assert.Same(carried, filter);
    }

    [Fact]
    public void A_carried_null_filter_means_every_event_even_when_the_config_has_a_minimum_level()
    {
        Assert.Null(StartedFilter(new TimelineController.CarriedFilter(null)));
    }

    [Fact]
    public void A_set_started_without_a_carried_filter_takes_the_config_minimum_level()
    {
        EventFilter? filter = StartedFilter(initialFilter: null);

        Assert.Equal(LogLevel.Info, filter!.MinLevel);
    }

    /// <summary>The filter of a controller over a config whose minimum level is info, built with <paramref name="initialFilter"/>.</summary>
    private EventFilter? StartedFilter(TimelineController.CarriedFilter? initialFilter)
    {
        using var set = new LogSet(1, minLevel: "info");
        LogStore store = new(set.Config);
        try
        {
            using var controller = new TimelineController(
                _app,
                store,
                new LogStoreDetailSource(store),
                set.Config,
                new FakeEditorHost(_app),
                _posted.Post,
                initialFilter: initialFilter);
            return controller.Filter;
        }
        finally
        {
            store.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private (LogvuConfig? Value, string? Error) Reload(string path)
    {
        _reloads.Add(path);
        return _reloadResult;
    }

    /// <summary>Sends a key through the window's routing: the focused view first, then the window. Returns whether it was handled.</summary>
    private bool Send(Key key) => _controller.Window.NewKeyDownEvent(key);

    /// <summary>
    /// Runs the window in the application's loop and sends the key on its first iteration. Returns true when the window stopped by itself;
    /// the loop is bounded, and a window that does not stop is stopped by the bound and the result is false.
    /// </summary>
    private bool RunWindow(Key key)
    {
        const int MaxIterations = 40;
        int iteration = 0;
        bool stoppedItself = true;
        EventHandler<EventArgs<IApplication?>> handler = (_, _) =>
        {
            iteration++;
            if (iteration == 1)
            {
                Send(key);
            }

            if (iteration < MaxIterations)
            {
                return;
            }

            stoppedItself = false;
            _app.RequestStop();
            _app.RequestStop(_controller.Window);
        };

        _app.Iteration += handler;
        _app.Run(_controller.Window);
        _app.Iteration -= handler;
        return stoppedItself;
    }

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
        _next.Dispose();
        _set.Dispose();
    }

    /// <summary>The editor seam: records the calls, and returns the saved flag or throws the failure.</summary>
    private sealed class FakeConfigEditor
    {
        public List<string> Paths { get; } = [];

        public List<TabConfigEditorOptions> Options { get; } = [];

        public bool Saved { get; set; }

        public Exception? Fail { get; set; }

        public void Edit(string path, TabConfigEditorOptions options, Action<bool> closed)
        {
            Paths.Add(path);
            Options.Add(options);
            if (Fail is not null)
            {
                throw Fail;
            }

            closed(Saved);
        }
    }
}
