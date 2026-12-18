using System.Diagnostics;
using Dbx.Core;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Language;
using Dbx.Core.Schema;
using Terminal.Gui.ViewBase;
using Dbx.Core.Execution;
using Dbx.Core.Templates;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>
/// The run of one query tab, as the window keeps it: its results (with the number of the latest run), its runner, made on the first run and
/// closed with the tab, and the cancellation of the running query.
/// </summary>
internal sealed class QueryRun
{
    /// <summary>Creates the run state of a query tab, with its results.</summary>
    /// <param name="results">The results of the tab.</param>
    public QueryRun(QueryResults results)
    {
        ArgumentNullException.ThrowIfNull(results);
        Results = results;
    }

    /// <summary>The results of the tab: the latest run and its state.</summary>
    public QueryResults Results { get; }

    public TablesAndViewsView? Definitions { get; set; }

    /// <summary>The tab's runner, or null until its first run.</summary>
    public IQueryRunner? Runner { get; set; }

    /// <summary>Cancels the running query, or null when none runs.</summary>
    public CancellationTokenSource? Cancel { get; set; }

    /// <summary>
    /// The parameter values the tab's last parameters dialog was given, by name, for the next dialog of the tab to start with. Kept for the
    /// session with the tab.
    /// </summary>
    public IReadOnlyDictionary<string, ParameterEntry> Parameters { get; set; } = new Dictionary<string, ParameterEntry>();
}

/// <summary>
/// The query runs of the window: F5 and Shift+F5, the sink that carries a run's results to the UI thread, the status of a running query, the
/// closing of a query tab's session, and the copies of the results.
/// </summary>
/// <remarks>
/// Every callback of a run is marshalled to the UI thread with <see cref="IApplication.Invoke(Action)"/> and tagged with the query tab and the
/// run's number; it is applied only when the tab still has that run (see <see cref="Deliver"/>). A tab that is closed or a run that is replaced
/// drops its late callbacks. A session is closed off the UI thread, so that no sink callback is in the way of its close.
/// </remarks>
internal sealed partial class MainWindow
{
    // The text of F5 while a run is going.
    private const string AlreadyRunning = "A query is already running in this tab.";

    // How often the status of a running query is drawn again: once a second, as the whole seconds of the status change.
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    // The longest the quit waits for the running sessions to close.
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(5);

    private static readonly Stopwatch ProcessWatch = Stopwatch.StartNew();

    private readonly Dictionary<QueryTab, QueryRun> _runs = new();
    private IQueryRunnerFactory _runnerFactory = null!;
    private object? _ticker;

    /// <summary>Writes a raw control sequence to the terminal, which is how a copy reaches the clipboard. A test sets it to read what is written.</summary>
    internal Action<string> WriteRaw { get; set; } = null!;

    /// <summary>Whether the query tab's latest run is running.</summary>
    /// <param name="query">The query tab.</param>
    internal bool HasRunningQuery(QueryTab query) => _runs.TryGetValue(query, out QueryRun? run) && run.Results.Running;

    /// <summary>The results of a query tab, or null when it has had no run.</summary>
    /// <param name="query">The query tab.</param>
    internal QueryResults? ResultsOf(QueryTab query) => _runs.TryGetValue(query, out QueryRun? run) ? run.Results : null;

    /// <summary>The clock of the process, the default clock of the runs.</summary>
    private static TimeSpan ProcessClock() => ProcessWatch.Elapsed;

    // Whether the selected query tab runs a query: the state of Shift+F5, and of F5 (which then says why it does nothing).
    private bool RunningSelected => Workspace.SelectedQueryTab is { } query && HasRunningQuery(query);

    // The results of the selected query tab, or null.
    private QueryResults? SelectedResults() => Workspace.SelectedQueryTab is { } query ? ResultsOf(query) : null;

    // The query tabs whose latest run is running, in no particular order.
    private List<QueryTab> RunningQueries() => _runs.Where(pair => pair.Value.Results.Running).Select(pair => pair.Key).ToList();

    // F5: the selection of the editor, or all of its text, runs in the selected query tab. A run clears the tab's previous results, and the tab's
    // first run makes its session from the current runner factory.
    private void RunQuery()
    {
        SyncEditors();
        if (Workspace.SelectedConnectionTab is not { } connection || Workspace.SelectedQueryTab is not { } query || !_editors.TryGetValue(query, out QueryEditor? editor))
        {
            return;
        }

        if (HasRunningQuery(query))
        {
            ShowMessage(AlreadyRunning);
            return;
        }

        string selected = editor.HasSelection ? editor.SelectedText : string.Empty;
        (string text, int firstLine) = RunInput.Of(editor.Text, editor.HasSelection ? editor.SelectionStart : 0, selected);
        if (text.Trim().Length == 0)
        {
            ShowMessage("There is no query to run.");
            return;
        }

        // A text with parameters asks for their values first; Cancel in the dialog runs nothing.
        ParameterValues? values = null;
        QueryRun run = RunOf(query);
        IReadOnlyList<ParameterField> fields = QueryParameters.Fields(text, connection.Spec, DeclaredParameters(query, connection.Spec));
        if (fields.Count > 0)
        {
            ParameterAnswer? answer = ParametersDialog.Ask(
                _app,
                fields,
                run.Parameters,
                entries => QueryParameters.Values(text, connection.Spec, entries));
            if (answer is null)
            {
                return;
            }

            values = answer.Values;
            run.Parameters = answer.Entered;
        }

        StartRun(run, query, connection.Spec, text, firstLine, values);
    }

    private void ShowDefinition(int? offset = null)
    {
        if (_shown is not { } editor || Workspace.SelectedQueryTab is not { } query ||
            Workspace.SelectedConnectionTab is not { } connection) return;

        editor.CloseCompletion();
        if (SchemaInfoOf(connection) is not { } schema)
        {
            ShowMessage("Schema unavailable. Wait for it to load or refresh with Alt+R.");
            return;
        }

        if (SqlVocabulary.For(connection.Spec.ProviderInfo.Dialect) is not { } vocabulary)
        {
            ShowMessage("Definition lookup is unavailable for this provider.");
            return;
        }
        if (SqlDefinition.At(editor.Text, offset ?? editor.CaretOffset, vocabulary.Dialect, schema) is not { } obj)
        {
            ShowMessage("No matching table or view at the cursor.");
            return;
        }

        var run = RunOf(query);
        if (run.Definitions is null)
        {
            run.Definitions = new TablesAndViewsView(TabContext(connection), definitionsOnly: true)
            {
                Width = Dim.Fill(), Height = Dim.Fill(), Visible = false,
            };
            _results.Add(run.Definitions);
            if (run.Definitions.FindBar is { } findBar)
            {
                _hints.Follow(findBar);
            }
        }
        _search.Close();
        run.Results.ShowDefinitions();
        RefreshResults();
        var kind = obj.Kind == SchemaObjectKind.View ? CatalogObjectKind.View : CatalogObjectKind.Table;
        run.Definitions.ShowDefinition(new CatalogObject(new CatalogObjectRef(obj.Schema, obj.Name), kind, [], null));
    }

    // The run state of a query tab, made on its first run or definition lookup.
    private QueryRun RunOf(QueryTab query)
    {
        if (!_runs.TryGetValue(query, out QueryRun? run))
        {
            run = new QueryRun(new QueryResults());
            _runs[query] = run;
        }

        return run;
    }

    // Starts a run: the results are cleared and the sink is given the run's number. A runner that cannot start the run reports its error as the
    // run's own error, so the results show it.
    private void StartRun(QueryRun run, QueryTab query, ConnectionSpec spec, string text, int firstLine, ParameterValues? values)
    {
        run.Results.Start(_clock());
        var cancel = new CancellationTokenSource();
        run.Cancel = cancel;
        var sink = new RunSink(this, query, run.Results.Run);
        try
        {
            run.Runner ??= _runnerFactory.Create(spec);
            _ = run.Runner.RunAsync(text, firstLine, values, sink, cancel.Token);
        }
        catch (DbxException ex)
        {
            sink.Message(new ExecutionMessage(MessageKind.Error, ex.Message, null));
            sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, ex.Message, null));
        }

        Refresh();
        EnsureTicking();
    }

    // Shift+F5: the selected query tab's running query is cancelled. The run ends with a Cancelled summary when the session reports it.
    private void CancelQuery()
    {
        if (Workspace.SelectedQueryTab is { } query && _runs.TryGetValue(query, out QueryRun? run) && run.Results.Running)
        {
            run.Cancel?.Cancel();
        }
    }

    // Applies a callback of a run on the UI thread, when the query tab still has that run. Then the views are drawn again.
    private void Deliver(QueryTab query, int run, Action<QueryRun> apply)
    {
        if (_runs.TryGetValue(query, out QueryRun? current) && current.Results.Run == run)
        {
            apply(current);
            Refresh();
            EnsureTicking();
        }
    }

    // The end of a run: its summary is kept, and it is no longer cancellable.
    private void FinishRun(QueryTab query, int run, ExecutionSummary summary) =>
        Deliver(query, run, current =>
        {
            current.Results.Finish(summary);
            current.Cancel = null;
        });

    // Starts the status ticker when a run runs and no ticker is set: it draws the status again each second, and stops when no run runs.
    private void EnsureTicking()
    {
        if (_ticker is null && _runs.Values.Any(run => run.Results.Running))
        {
            _ticker = _app.AddTimeout(TickInterval, Tick);
        }
    }

    // The ticker's callback, on the UI thread: the status is drawn again, and the ticker ends with the last run.
    private bool Tick()
    {
        RefreshResults();
        if (_runs.Values.Any(run => run.Results.Running))
        {
            return true;
        }

        _ticker = null;
        return false;
    }

    // Shows the results of the selected query tab in the divider and the pane: the tabs with the selected one, and the status.
    internal void RefreshResults()
    {
        QueryResults? results = SelectedResults();
        int tab = results?.SelectedTab ?? -1;
        var labels = new List<string>();
        if (results is { HasRun: true })
        {
            for (int i = 0; i < results.ResultSets.Count; i++)
            {
                labels.Add("Result " + (i + 1));
            }

            labels.Add("Messages");
        }

        if (results is { HasDefinitions: true }) labels.Add("Definitions");
        _divider.Show(labels, tab, results is null ? string.Empty : ResultsStatus.Text(results, tab, _clock()));
        _results.Show(results, results is { DefinitionsSelected: true } && Workspace.SelectedQueryTab is { } query
            ? _runs[query].Definitions : null);
    }

    // Cancels a run and closes its session off the UI thread. The task completes when the session is closed; the window does not wait for it
    // unless it quits.
    private Task CloseRun(QueryRun run)
    {
        if (run.Definitions is { } view)
        {
            view.Shutdown();
            if (_results.Definitions == view) _results.Show(null);
            _results.Remove(view);
            if (view.FindBar is { } findBar)
            {
                _hints.Unfollow(findBar);
            }

            view.Dispose();
        }
        run.Cancel?.Cancel();
        run.Cancel = null;
        return run.Runner is { } runner
            ? Task.Run(async () => await runner.DisposeAsync().ConfigureAwait(false))
            : Task.CompletedTask;
    }

    // The quit: every run is cancelled and its session closed, and the quit waits for the closes for at most the limit.
    private void WaitForRunsToClose(TimeSpan limit)
    {
        Task[] closing = _runs.Values.Select(CloseRun).ToArray();
        _runs.Clear();
        try
        {
            _ = Task.WaitAll(closing, limit);
        }
        catch (AggregateException)
        {
            // A session that failed to close is not reported: the window is going away.
        }
    }

    // Ctrl+C in the results: the text goes to the terminal's clipboard as OSC 52. A text too large for one sequence is not copied, and the window
    // says so, as the log viewer does.
    private void CopyText(string text)
    {
        if (!Osc52.Fits(text))
        {
            ShowMessage("Text too large to copy");
            return;
        }

        WriteRaw(Osc52.Build(text));
        ShowMessage("Copied.");
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_ticker is { } ticker)
            {
                _app.RemoveTimeout(ticker);
                _ticker = null;
            }

            foreach (QueryRun run in _runs.Values)
            {
                _ = CloseRun(run);
            }

            _runs.Clear();

            // The views of the built-in tabs are shut down here; the base disposes them with the window.
            foreach (BuiltInTabView view in _builtInViews.Values)
            {
                view.Shutdown();
                if (view.FindBar is { } findBar)
                {
                    _hints.Unfollow(findBar);
                }
            }

            _builtInViews.Clear();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// The sink of one run of a query tab. Its calls come on the session's thread; each one is marshalled to the UI thread with the tab and the
    /// run's number, and applied there only while the tab has that run.
    /// </summary>
    private sealed class RunSink : IExecutionSink
    {
        private readonly MainWindow _window;
        private readonly QueryTab _query;
        private readonly int _run;

        /// <summary>Creates the sink of a run.</summary>
        /// <param name="window">The window the run belongs to.</param>
        /// <param name="query">The query tab that runs.</param>
        /// <param name="run">The run's number.</param>
        public RunSink(MainWindow window, QueryTab query, int run)
        {
            _window = window;
            _query = query;
            _run = run;
        }

        /// <inheritdoc/>
        public void ResultSetStarted(int index, IReadOnlyList<ResultColumn> columns)
        {
            List<ResultColumn> copy = columns.ToList();
            Post(results => results.ResultSetStarted(index, copy));
        }

        /// <inheritdoc/>
        public void RowsAdded(int index, IReadOnlyList<object?[]> rows)
        {
            List<object?[]> copy = rows.ToList();
            Post(results => results.RowsAdded(index, copy));
        }

        /// <inheritdoc/>
        public void ResultSetEnded(int index, long rowCount, bool capped) => Post(results => results.ResultSetEnded(index, rowCount, capped));

        /// <inheritdoc/>
        public void Message(ExecutionMessage message) => Post(results => results.Message(message));

        /// <inheritdoc/>
        public void Finished(ExecutionSummary summary)
        {
            QueryTab query = _query;
            int run = _run;
            MainWindow window = _window;
            window._app.Invoke(() => window.FinishRun(query, run, summary));
        }

        // Applies a call to the run's results on the UI thread.
        private void Post(Action<QueryResults> apply)
        {
            QueryTab query = _query;
            int run = _run;
            MainWindow window = _window;
            window._app.Invoke(() => window.Deliver(query, run, current => apply(current.Results)));
        }
    }
}
