using System.Globalization;
using Shared.Core;
using Terminal.Gui.App;

namespace Termex;

/// <summary>
/// Runs the file jobs of the workspace, one at a time, while the user edits. The job runs on a thread of its own, because it may block on a question
/// until the user answers, which a pool thread should not do. Everything else is on the UI thread: the job's guards and questions are posted there,
/// and its result comes back there, so the runner's state is never touched from two threads.
/// </summary>
/// <remarks>
/// A question is only held here (<see cref="Question"/>); the workspace decides when the user sees it. Every wait of the job ends when the job is
/// cancelled or the runner is disposed, so the job never holds the UI thread, and the UI thread never waits for a job that is blocked on it.
/// </remarks>
internal sealed class FileJobRunner : IDisposable
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan WorkerWait = TimeSpan.FromSeconds(3);
    private static readonly ConflictAnswer Stopped = new(ConflictChoice.Cancel, false);
    private const string StoppedRefusal = "The job was cancelled.";

    private readonly IApplication _app;
    private readonly Func<string, string, string?> _guard;
    private readonly Func<FileJobRequest, IFileJobHost, FileJobProgress, CancellationToken, FileJobResult> _job;
    private Run? _run;
    private (FileJobKind Kind, FileJobResult Result)? _unseen;
    private string? _shown;
    private bool _disposed;

    /// <summary>Creates the runner. It is used on the UI thread only.</summary>
    /// <param name="app">The application. Its UI thread receives the guards, the questions and the result.</param>
    /// <param name="guard">Decides whether an operation on a path may go ahead, as <see cref="IFileJobHost.Guard"/> asks. Null means allowed.</param>
    /// <param name="job">Runs a job. Null runs <see cref="FileJob.Run"/>; a test replaces it.</param>
    internal FileJobRunner(
        IApplication app,
        Func<string, string, string?> guard,
        Func<FileJobRequest, IFileJobHost, FileJobProgress, CancellationToken, FileJobResult>? job = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(guard);
        _app = app;
        _guard = guard;
        _job = job ?? FileJob.Run;
    }

    /// <summary>Raised on the UI thread when the state changed, including a change of <see cref="Status"/> during a job.</summary>
    public event Action? Changed;

    /// <summary>Whether a job is running, including one that is cancelling.</summary>
    public bool IsRunning => _run is not null;

    /// <summary>The kind of the running job, or null when none runs.</summary>
    public FileJobKind? Kind => _run is null ? null : EffectiveKind(_run.Request);

    /// <summary>
    /// The kind a job is named by in the status, the menus and the problems: a copy out of an archive is a copy for the user, so it is
    /// <see cref="FileJobKind.Copy"/>, although the job is an extract. Every other job is named by its own kind.
    /// </summary>
    internal static FileJobKind EffectiveKind(FileJobRequest request) => request.Extract?.Selection is not null ? FileJobKind.Copy : request.Kind;

    /// <summary>
    /// The short text of the running job, such as "Copying 45%", or the problems of the last job until they are seen, such as "Copy: 3 problems".
    /// Null when there is nothing to show.
    /// </summary>
    public string? Status
    {
        get
        {
            Run? run = _run;
            if (run is not null) return RunningStatus(run);
            return _unseen is { } unseen ? $"{Verb(unseen.Kind)}: {Problems(unseen.Result.Errors.Count)}" : null;
        }
    }

    /// <summary>Whether the running job waits for an answer to <see cref="Question"/> or <see cref="SetAside"/>.</summary>
    public bool NeedsAnswer => _run?.Question is not null || _run?.Batch is not null || _run?.SetAside is not null;

    /// <summary>The conflict the running job waits for, or null.</summary>
    public FileConflict? Question => _run?.Question?.Conflict;

    public ConflictBatch? Batch => _run?.Batch?.Batch;

    /// <summary>The items that could not go to the Trash, which the running job waits to delete or keep, or null.</summary>
    public IReadOnlyList<FileJobError>? SetAside => _run?.SetAside?.Items;

    /// <summary>The path of the entry the running job is handling, or null.</summary>
    public string? CurrentPath => _run?.Progress.Current;

    /// <summary>
    /// The kind and the result of the last job that had problems, until <see cref="MarkSeen"/> is called. A later job with problems replaces it;
    /// one without leaves it.
    /// </summary>
    public (FileJobKind Kind, FileJobResult Result)? Unseen => _unseen;

    /// <summary>The verb of a job kind, as the status and the menus name it: "Copy", "Move", "Extract" or "Delete".</summary>
    internal static string Verb(FileJobKind kind) => kind switch
    {
        FileJobKind.Copy => "Copy",
        FileJobKind.Move => "Move",
        FileJobKind.Extract => "Extract",
        _ => "Delete",
    };

    /// <summary>
    /// Starts a job. <paramref name="completed"/> is called once, on the UI thread, when the job ends: after a cancel, after an error, and when the
    /// runner is disposed too.
    /// </summary>
    /// <returns>False, and nothing is started, when a job is already running or the runner is disposed.</returns>
    public bool Start(FileJobRequest request, Action<FileJobResult> completed)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(completed);
        if (_disposed || _run is not null) return false;

        var run = new Run(request, completed);
        _run = run;
        run.Thread = new Thread(() => Work(run)) { IsBackground = true, Name = "termex file job" };
        run.Thread.Start();
        _app.AddTimeout(ProgressInterval, () => Tick(run));
        Raise();
        return true;
    }

    /// <summary>Stops the running job. Its waits end at once, so a question it waits for is answered with a cancel. Does nothing when no job runs.</summary>
    public void Cancel()
    {
        Run? run = _run;
        if (run is null || run.Stopping) return;
        run.Question = null;
        run.Batch = null;
        run.SetAside = null;
        run.Cancellation.Cancel();
        Raise();
    }

    /// <summary>Gives the answer to <see cref="Question"/>, which lets the job go on. Does nothing when no question is pending.</summary>
    public void Answer(ConflictAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (_run?.Question is not { } question) return;
        _run!.Question = null;
        question.Answer.TrySetResult(answer);
        Raise();
    }

    public void AnswerBatch(ConflictResolution answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (_run?.Batch is not { } pending) return;
        _run!.Batch = null;
        pending.Answer.TrySetResult(answer);
        Raise();
    }

    /// <summary>
    /// Gives the answer to <see cref="SetAside"/>: true to delete those items permanently, false to leave them. Does nothing when no question is
    /// pending.
    /// </summary>
    public void AnswerSetAside(bool deletePermanently)
    {
        if (_run?.SetAside is not { } pending) return;
        _run!.SetAside = null;
        pending.Answer.TrySetResult(deletePermanently);
        Raise();
    }

    /// <summary>Clears <see cref="Unseen"/>, once the user has been shown the problems.</summary>
    public void MarkSeen()
    {
        if (_unseen is null) return;
        _unseen = null;
        Raise();
    }

    /// <summary>
    /// Cancels the running job and waits for its thread for a few seconds at most. Its <c>completed</c> is called here when it has not been
    /// called yet, with the result of a cancelled job.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Run? run = _run;
        if (run is null) return;
        run.Question = null;
        run.Batch = null;
        run.SetAside = null;
        run.Cancellation.Cancel();
        run.Thread?.Join(WorkerWait);
        Finish(run, new FileJobResult(0, 0, [], Cancelled: true, []));
    }

    // The job's thread: runs the job, then posts its result to the UI thread. An exception of the job becomes an error in the result.
    private void Work(Run run)
    {
        FileJobResult result;
        try
        {
            result = _job(run.Request, new Host(this, run), run.Progress, run.Cancellation.Token);
        }
        catch (Exception ex)
        {
            string path = run.Request.Sources.FirstOrDefault() ?? string.Empty;
            result = new FileJobResult(0, 0, [new FileJobError(path, ex.Message)], false, []);
        }

        _app.Invoke(() => Finish(run, result));
    }

    // Asks the UI thread for the guard's answer. The wait ends when the job is cancelled, even if the UI thread never runs the request.
    private string? Guard(Run run, string operation, string path)
    {
        CancellationToken token = run.Cancellation.Token;
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => answer.TrySetResult(StoppedRefusal));
        _app.Invoke(() =>
        {
            if (token.IsCancellationRequested) return;
            try
            {
                answer.TrySetResult(_guard(operation, path));
            }
            catch (Exception ex)
            {
                answer.TrySetException(ex);
            }
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    // Posts the conflict to the UI thread, where it is held until Answer, then waits for the answer. A cancel answers with a cancel.
    private ConflictAnswer Resolve(Run run, FileConflict conflict)
    {
        CancellationToken token = run.Cancellation.Token;
        var answer = new TaskCompletionSource<ConflictAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => answer.TrySetResult(Stopped));
        _app.Invoke(() =>
        {
            if (run.Finished || token.IsCancellationRequested) return;
            run.Question = new PendingQuestion(conflict, answer);
            Raise();
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    private ConflictResolution ResolveBatch(Run run, ConflictBatch batch)
    {
        CancellationToken token = run.Cancellation.Token;
        var answer = new TaskCompletionSource<ConflictResolution>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => answer.TrySetResult(new ConflictResolution(new Dictionary<string, ConflictDecision>(), true)));
        _app.Invoke(() =>
        {
            if (run.Finished || token.IsCancellationRequested) return;
            run.Batch = new PendingBatch(batch, answer);
            Raise();
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    // Posts the items that could not go to the Trash to the UI thread, where they are held until AnswerSetAside, then waits for the answer. A cancel
    // answers false: the items are left where they are.
    private bool DeletePermanently(Run run, IReadOnlyList<FileJobError> setAside)
    {
        CancellationToken token = run.Cancellation.Token;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => answer.TrySetResult(false));
        _app.Invoke(() =>
        {
            if (run.Finished || token.IsCancellationRequested) return;
            run.SetAside = new PendingSetAside(setAside, answer);
            Raise();
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    // Runs on the UI thread when the job has returned, or when the runner is disposed. It is done once.
    private void Finish(Run run, FileJobResult result)
    {
        if (run.Finished) return;
        run.Finished = true;
        run.Question = null;
        run.Batch = null;
        run.SetAside = null;
        _run = null;
        if (result.Errors.Count > 0) _unseen = (EffectiveKind(run.Request), result);
        run.Completed(result);
        Raise();
    }

    // The timer of a running job: it raises the change when the status text changed, and stops with the job.
    private bool Tick(Run run)
    {
        if (_disposed || run.Finished) return false;
        if (Status != _shown) Raise();
        return true;
    }

    private void Raise()
    {
        _shown = Status;
        Changed?.Invoke();
    }

    private static string RunningStatus(Run run)
    {
        FileJobKind kind = EffectiveKind(run.Request);
        if (run.Stopping) return "Cancelling…";
        if (run.Question is not null || run.Batch is not null || run.SetAside is not null) return $"{Verb(kind)} needs an answer";
        FileJobProgress progress = run.Progress;
        return ProgressText(kind, progress.BytesDone, progress.BytesTotal, progress.ItemsDone, progress.ItemsTotal);
    }

    /// <summary>
    /// The progress of a running job as the status shows it: "Copying 45%" by bytes when the bytes are counted, else by items, else "Copying…"; a
    /// delete or a move to the Trash counts the items removed. Pure.
    /// </summary>
    internal static string ProgressText(FileJobKind kind, long bytesDone, long? bytesTotal, int itemsDone, int? itemsTotal)
    {
        if (kind is FileJobKind.Delete or FileJobKind.Trash) return $"Deleting {itemsDone.ToString("N0", CultureInfo.InvariantCulture)}";

        string word = kind switch
        {
            FileJobKind.Copy => "Copying",
            FileJobKind.Extract => "Extracting",
            _ => "Moving",
        };
        if (bytesTotal is > 0 and var bytes) return $"{word} {Percent(bytesDone, bytes)}%";
        if (itemsTotal is > 0 and var items) return $"{word} {Percent(itemsDone, items)}%";
        return $"{word}…";
    }

    private static long Percent(long done, long total) => Math.Min(100, done * 100 / total);

    private static string Problems(int count) =>
        count == 1 ? "1 problem" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} problems";

    // The state of one job. The UI thread owns the fields; the job's thread reads only the token and the progress.
    private sealed class Run(FileJobRequest request, Action<FileJobResult> completed)
    {
        public FileJobRequest Request { get; } = request;
        public Action<FileJobResult> Completed { get; } = completed;
        public FileJobProgress Progress { get; } = new();
        public CancellationTokenSource Cancellation { get; } = new();
        public Thread? Thread { get; set; }
        public bool Finished { get; set; }
        public PendingQuestion? Question { get; set; }
        public PendingBatch? Batch { get; set; }
        public PendingSetAside? SetAside { get; set; }
        public bool Stopping => Cancellation.IsCancellationRequested;
    }

    private sealed record PendingQuestion(FileConflict Conflict, TaskCompletionSource<ConflictAnswer> Answer);

    private sealed record PendingBatch(ConflictBatch Batch, TaskCompletionSource<ConflictResolution> Answer);

    private sealed record PendingSetAside(IReadOnlyList<FileJobError> Items, TaskCompletionSource<bool> Answer);

    // The host the job asks. Its calls run on the job's thread and are answered through the runner.
    private sealed class Host(FileJobRunner runner, Run run) : IConflictBatchHost
    {
        public ConflictResolution ResolveBatch(ConflictBatch batch) => runner.ResolveBatch(run, batch);

        public ConflictAnswer Resolve(FileConflict conflict) => runner.Resolve(run, conflict);

        public string? Guard(string operation, string path) => runner.Guard(run, operation, path);

        public bool DeletePermanently(IReadOnlyList<FileJobError> setAside) => runner.DeletePermanently(run, setAside);
    }
}
