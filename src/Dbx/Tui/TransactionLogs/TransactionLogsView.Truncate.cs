using Dbx.Core.TransactionLogs;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Dbx.Tui;

/// <summary>
/// The truncation run. The databases are taken one at a time: each call of the loader runs off the UI thread, and its end is applied on the UI
/// thread, which then starts the next one. So the current database and a requested stop are always exact.
/// </summary>
/// <remarks>
/// A run ends when no database is left, or no further one is to start (Shift+F5, or the tab is closing). Every statement that could not be
/// restored is kept until it has been shown in a dialog: after the run, or, when the tab is closing, by <see cref="ReportStoppedWork"/>.
/// Shutdown cancels the current call; the core still sets the recovery model back, and its late result changes nothing.
/// </remarks>
internal sealed partial class TransactionLogsView
{
    private Run? _run;

    // The statements that could not be restored and have not been shown in the dialog yet.
    private readonly List<string> _unreported = [];

    /// <inheritdoc/>
    public override string? RunningWork => _run is { } run ? $"The transaction log of '{run.Current.Database}' is being truncated." : null;

    /// <inheritdoc/>
    public override string? StoppingText => _run is not { } run ? null
        : TransactionLogRows.BreaksChain(run.Current)
            ? $"Stopping… The recovery model of '{run.Current.Database}' is being set back.\n\n"
                + "If you leave without waiting, the database may stay in SIMPLE recovery."
            : $"Stopping… The truncation of '{run.Current.Database}' is being cancelled.\n\n"
                + "If you leave without waiting, you do not learn how it ended.";

    /// <inheritdoc/>
    public override Task StopWork()
    {
        if (_run is not { } run)
        {
            return Task.CompletedTask;
        }

        run.Closing = true;
        run.StopRequested = true;
        run.Cancel.Cancel();
        return run.Done.Task;
    }

    /// <inheritdoc/>
    public override void ReportStoppedWork() => ShowUnrestored();

    // Delete: the marked databases, or the cursor's row when none is marked; asks, then runs.
    private void Truncate()
    {
        if (_run is not null)
        {
            Notice("A truncation is already running.");
            return;
        }

        List<TransactionLogInfo> targets = _marks.Count > 0
            ? _databases.Where(info => _marks.Contains(info.Database)).ToList()
            : SelectedRow() is { } row ? [row.Info] : [];
        if (targets.Count == 0)
        {
            Notice(NoSelection);
            return;
        }

        if (targets[0].Reason is { } reason)
        {
            Notice($"{targets[0].Database} cannot be truncated: {reason}");
            return;
        }

        if (Confirm.Choose(_app, "Truncate transaction logs", ConfirmFields(targets), "Truncate", "Cancel") != 0
            || _shutdown)
        {
            return;
        }

        // A load in progress would put sizes from before the run over those of the outcomes; the list loads again after the run.
        CancelLoad();
        _run = new Run(targets);
        StartNext(_run);
    }

    // The question: the databases and their size, and after a blank row the paragraph about the chains of log backups, in the warning colour.
    private static List<DialogField> ConfirmFields(IReadOnlyList<TransactionLogInfo> targets)
    {
        var fields = new List<DialogField> { new("", TransactionLogRows.ConfirmQuestion(targets)) };
        if (TransactionLogRows.ConfirmChain(targets) is { } chain)
        {
            fields.Add(new("", ""));
            fields.Add(new("", chain, FieldKind.Warning));
        }

        return fields;
    }

    // Shift+F5: no further database starts.
    private void StopAfterCurrent()
    {
        if (_run is not { } run)
        {
            Notice("No truncation is running.");
            return;
        }

        run.StopRequested = true;
        Notice($"stopping after {run.Current.Database}…");
    }

    private void StartNext(Run run)
    {
        TransactionLogInfo info = run.Targets[run.Next++];
        run.Current = info;
        _results[info.Database] = TransactionLogResult.Running;
        ApplyRows();

        CancellationToken token = run.Cancel.Token;
        bool mayBreakChain = TransactionLogRows.BreaksChain(info);
        run.Task = Task.Run(() => _loader.TruncateAsync(_connection.Spec, info.Database, mayBreakChain, token), CancellationToken.None);
        _ = run.Task.ContinueWith(
            done => _app.Invoke(() => Truncated(run, info.Database, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // The end of one database's call, on the UI thread.
    private void Truncated(Run run, string database, Task<TruncateOutcome> done)
    {
        if (_shutdown || run != _run)
        {
            return;
        }

        if (done.IsCanceled)
        {
            _results[database] = TransactionLogResult.Stopped;
            run.Summary = run.Summary with { Stopped = run.Summary.Stopped + 1 };
        }
        else if (done.IsFaulted)
        {
            _results[database] = TransactionLogRows.FailedResult(FailureMessage(done.Exception!));
            run.Summary = run.Summary with { Failed = run.Summary.Failed + 1 };
        }
        else
        {
            Apply(run, database, done.Result);
        }

        if (!run.StopRequested && run.Next < run.Targets.Count)
        {
            StartNext(run);
            return;
        }

        _run = null;
        // The results are shown once, in the dialog; the rows keep none of them after the run (see Apply for the statements that stay).
        var lines = run.Targets.Select(info => (info.Database, _results.GetValueOrDefault(info.Database))).ToList();
        _results.Clear();
        ApplyRows();
        run.Done.TrySetResult();
        if (run.Closing)
        {
            return;
        }

        string summary = TransactionLogRows.Summary(run.Summary with { NotStarted = run.Targets.Count - run.Next });
        StartLoad();
        Report(summary, lines);
    }

    // The end of a run that is not closing: its results in a dialog now when the tab is shown, else when it is shown next. A statement to run
    // is shown at once when the tab is not shown, and the results then leave it out; when they are shown, they include it.
    private void Report(string summary, IReadOnlyList<(string Database, TransactionLogResult? Result)> lines)
    {
        if (IsShown())
        {
            _unreported.Clear();
            ShowResults(TransactionLogRows.Results(summary, lines, statements: true));
            return;
        }

        ShowUnrestored();
        _pendingResults = TransactionLogRows.Results(summary, lines, statements: false);
        _showMessage($"Truncation finished: {summary}");
    }

    // The results of a run, in a dialog of their own.
    private void ShowResults(StyledText text)
    {
        using var dialog = new ValueDialog(_app, "Truncation results", text, _copy);
        _app.Run(dialog);
    }

    // Whether the tab is shown: it and each view it is in are visible.
    private bool IsShown()
    {
        for (View? view = this; view is not null; view = view.SuperView)
        {
            if (!view.Visible)
            {
                return false;
            }
        }

        return true;
    }

    // Puts an outcome in its row: the result, the sizes, the mark, and the counts of the run.
    private void Apply(Run run, string database, TruncateOutcome outcome)
    {
        _results[database] = TransactionLogRows.ResultOf(outcome);
        TransactionLogSummary summary = run.Summary;
        summary = outcome.Kind switch
        {
            TruncateKind.Truncated => summary with
            {
                Truncated = summary.Truncated + 1,
                FreedBytes = summary.FreedBytes + Math.Max(0, (outcome.BeforeBytes ?? 0) - (outcome.AfterBytes ?? outcome.BeforeBytes ?? 0)),
            },
            TruncateKind.Failed => summary with { Failed = summary.Failed + 1 },
            TruncateKind.Cancelled => summary with { Stopped = summary.Stopped + 1 },
            _ => summary with { NotTruncated = summary.NotTruncated + 1 },
        };
        if (outcome.RestoreStatement is { } statement)
        {
            summary = summary with { NotSetBack = summary.NotSetBack + 1 };
            _unreported.Add(statement);
            // The model the database had before the run is the one a later load must show again for the statement to go.
            _unrestored[database] = new TransactionLogRestore(statement, run.Current.RecoveryModel);
        }

        run.Summary = summary;
        if (outcome.Kind == TruncateKind.Truncated)
        {
            _marks.Remove(database);
        }

        int index = _databases.FindIndex(info => info.Database == database);
        if (index >= 0 && outcome.AfterBytes is { } after)
        {
            TransactionLogInfo info = _databases[index];
            // The used size is not in the outcome: it is not known once the size has changed, until the list is loaded again.
            _databases[index] = info with { TotalBytes = after, UsedBytes = after == info.TotalBytes ? info.UsedBytes : null };
        }
    }

    // The dialog of the statements the user has to run. It is shown once for each.
    private void ShowUnrestored()
    {
        if (_unreported.Count == 0)
        {
            return;
        }

        var fields = new List<DialogField>
        {
            new("", $"The recovery model could not be set back on {_connection.Title}. Run:", FieldKind.Warning),
        };
        fields.AddRange(_unreported.Select(statement => new DialogField("", statement)));
        _unreported.Clear();
        Confirm.Choose(_app, "Recovery model not set back", fields, "OK");
    }

    // Shutdown: the current call is cancelled, and the run's task ends with it.
    private void AbandonRun()
    {
        if (_run is not { } run)
        {
            return;
        }

        run.Cancel.Cancel();
        _ = run.Task!.ContinueWith(
            _ => run.Done.TrySetResult(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // One run: its databases in order, and how far it is.
    private sealed class Run(IReadOnlyList<TransactionLogInfo> targets)
    {
        public IReadOnlyList<TransactionLogInfo> Targets { get; } = targets;

        public CancellationTokenSource Cancel { get; } = new();

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The index of the next database to start.
        public int Next { get; set; }

        public TransactionLogInfo Current { get; set; } = targets[0];

        public Task<TruncateOutcome>? Task { get; set; }

        public bool StopRequested { get; set; }

        // The tab is closing: no summary, no reload, and the window shows the statements.
        public bool Closing { get; set; }

        public TransactionLogSummary Summary { get; set; } = new();
    }
}
