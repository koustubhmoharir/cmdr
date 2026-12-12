using Csvedit.Core.Document;

namespace Csvedit.Core.Formulas;

/// <summary>The status of formula values for the current document and view.</summary>
public enum FormulaEngineState
{
    /// <summary>The document has no formula columns.</summary>
    NoFormulas,

    /// <summary>The row index is still being built.</summary>
    WaitingForIndex,

    /// <summary>A calculation is running or waiting for the superseded job to exit.</summary>
    Computing,

    /// <summary>The full results or the requested live pages are available.</summary>
    Ready,

    /// <summary>Calculation would exceed the cell-read limit.</summary>
    TooCostly,

    /// <summary>The formula values would exceed the result budget.</summary>
    OverBudget,

    /// <summary>The calculation failed and a message is available.</summary>
    Failed,
}

/// <summary>Runs and publishes one document's formula jobs. Use this engine only on the UI thread.</summary>
public sealed partial class FormulaEngine : IDisposable
{
    private readonly CsvDocument _document;
    private readonly Action<Action> _post;
    private readonly Func<DocumentSnapshot, ColumnMap, DocumentOptions, CancellationToken, FormulaJobs.Outcome> _evaluate;
    private JobKey? _key;
    private DateTimeOffset _calculationTime;
    private RunningJob? _running;
    private Dictionary<int, FormulaValue[]>? _values;
    private bool _disposed;

    /// <summary>Creates an engine for the document. The post delegate schedules actions on the UI thread.</summary>
    public FormulaEngine(CsvDocument document, Action<Action> post) : this(document, post, FormulaJobs.Evaluate)
    {
    }

    /// <summary>Creates an engine with a calculation delegate that tests can gate.</summary>
    internal FormulaEngine(CsvDocument document, Action<Action> post,
        Func<DocumentSnapshot, ColumnMap, DocumentOptions, CancellationToken, FormulaJobs.Outcome> evaluate)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(post);
        _document = document;
        _post = post;
        _evaluate = evaluate;
        long budget = document.Options.FormulaResultBudgetBytes;
        long pageBudget = Math.Min(512 * 1024, budget / 8);
        _storeCache = new FormulaColumnStore.PageCache(pageBudget);
        _storeBudget = budget - pageBudget;
    }

    /// <summary>Gets the state for the latest document and view passed to <see cref="Update"/>.</summary>
    public FormulaEngineState State { get; private set; }

    /// <summary>Gets the current failure or limit message, when there is one.</summary>
    public string? Message { get; private set; }

    /// <summary>Raised on the UI thread when the published state changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Synchronizes the requested calculation with the current document and view.</summary>
    public void Update(ColumnMap map)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(map);

        var key = new JobKey(_document.Version, _document.StructureVersion, _document.Formulas.Revision, map, _document.FormulaMode);
        JobKey? oldKey = _key;
        bool keyChanged = _key != key;
        bool rulesChanged = _key is not { } previous || previous.Mode != key.Mode ||
            previous.FormulaRevision != key.FormulaRevision || previous.Map != map;
        _key = key;
        bool storedChanged = oldKey is { } prior && prior.StructureVersion != key.StructureVersion && _stored.Count > 0;
        if (keyChanged)
        {
            _calculationTime = DateTimeOffset.Now;
            _values = null;
            if (_activeStored is null) _running?.Cancellation.Cancel();
            ClearBasic();
            if (rulesChanged)
            {
                var previousRules = _rules;
                ClassifyBasic(key);
                storedChanged |= SynchronizeStored(previousRules, oldKey, key);
            }
        }

        if (_document.Formulas.Columns.IsEmpty)
        {
            Publish(FormulaEngineState.NoFormulas);
        }
        else if (_document.Index.Failure is { } failure)
        {
            if (_pendingStored.Count != 0)
            {
                StopStored();
                StoredMessage = failure.Message;
                storedChanged = true;
            }
            _pendingCopy?.Completion.TrySetException(failure);
            _pendingCopy = null;
            Publish(FormulaEngineState.Failed, failure.Message);
        }
        else if (!_document.Index.Complete)
        {
            Publish(FormulaEngineState.WaitingForIndex);
        }
        else if (key.Mode == FormulaMode.Basic)
        {
            UpdateBasic(keyChanged);
        }
        else if (keyChanged || State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex)
        {
            Publish(FormulaEngineState.Computing);
            if (!_disposed && _key == key && _running is null && State == FormulaEngineState.Computing && IsCurrent(key))
            {
                Start(key);
            }
        }

        if (storedChanged && !_disposed) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads a formula result by ID and zero-based row. Returns false while the value is unavailable.</summary>
    public bool TryGetValue(int formulaId, int row, out FormulaValue value)
    {
        value = FormulaValue.Blank;
        if (_disposed || _key is not { } key || !IsCurrent(key) || row < 0) return false;
        if (key.Mode == FormulaMode.Basic) return TryGetBasicValue(formulaId, row, out value);
        if (_values is not null && _values.TryGetValue(formulaId, out FormulaValue[]? column) && row < column.Length)
        {
            value = column[row];
            return true;
        }

        FormulaColumn? definition = _document.Formulas.Columns.FirstOrDefault(column => column.Id == formulaId);
        if (definition is not null && row < _document.RowCount && definition.FormulaAt(row) is null) return true;

        if ((State is FormulaEngineState.TooCostly or FormulaEngineState.OverBudget or FormulaEngineState.Failed) &&
            key.Map.ViewOf(ColumnId.Formula(formulaId)) >= 0 && row < _document.Rows.RowCount)
        {
            value = FormulaValue.NumberError;
            return true;
        }

        return false;
    }

    /// <summary>Cancels the running calculation and releases published results.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _values = null;
        _running?.Cancellation.Cancel();
        StopStored();
        foreach (StoredColumn column in _stored.Values) ReleaseStore(column.Values);
        _stored.Clear();
        ReleaseRetiredStoresOnClose();
        ClearBasic();
        _rules = [];
        _liveColumns = [];
    }

    /// <summary>Captures the current inputs and starts a calculation over the snapshot.</summary>
    private void Start(JobKey key)
    {
        DocumentSnapshot snapshot = _document.Snapshot();
        var job = new RunningJob(key, new CancellationTokenSource());
        _running = job;
        DocumentOptions options = _document.Options;
        Func<DocumentSnapshot, ColumnMap, DocumentOptions, CancellationToken, FormulaJobs.Outcome> evaluate = _evaluate;
        CancellationToken token = job.Cancellation.Token;
        _ = RunAndPost(
            () => evaluate(snapshot, key.Map, options, token),
            _post, outcome => Finish(job, outcome), token);
    }

    /// <summary>Posts the outcome only after the background task has exited.</summary>
    private static async Task RunAndPost(Func<FormulaJobs.Outcome> evaluate, Action<Action> post,
        Action<FormulaJobs.Outcome?> finish, CancellationToken cancellation)
    {
        FormulaJobs.Outcome? outcome;
        try
        {
            outcome = await Task.Run(evaluate, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            outcome = null;
        }
        catch (Exception exception)
        {
            outcome = new(FormulaEngineState.Failed, 0, Message: exception.Message);
        }

        post(() => finish(outcome));
    }

    /// <summary>Releases the completed job, publishes current results, or starts the latest pending calculation.</summary>
    private void Finish(RunningJob job, FormulaJobs.Outcome? outcome)
    {
        bool cancelled = job.Cancellation.IsCancellationRequested;
        job.Cancellation.Dispose();
        _running = null;
        ReleaseRetiredStores();
        if (_disposed || _key is not { } key || !IsCurrent(key)) return;

        if (job.Key == key && !cancelled && outcome is not null)
        {
            Publish(outcome.State, outcome.Message, outcome.Values);
        }
        else
        {
            Update(key.Map);
        }
    }

    /// <summary>Checks the live document identity before consuming results for the requested key.</summary>
    private bool IsCurrent(JobKey key) =>
        key.Version == _document.Version && key.StructureVersion == _document.StructureVersion &&
        key.FormulaRevision == _document.Formulas.Revision && key.Mode == _document.FormulaMode;

    /// <summary>Publishes the new state and notifies the window if the state or message changed.</summary>
    private void Publish(FormulaEngineState state, string? message = null, Dictionary<int, FormulaValue[]>? values = null)
    {
        bool changed = State != state || Message != message;
        State = state;
        Message = message;
        _values = values;
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Identifies the document data, definitions and immutable view used for a calculation.</summary>
    private readonly record struct JobKey(long Version, long StructureVersion, long FormulaRevision, ColumnMap Map, FormulaMode Mode);

    /// <summary>Identifies the one active calculation and its cancellation source.</summary>
    private sealed record RunningJob(JobKey Key, CancellationTokenSource Cancellation)
    {
        /// <summary>Gets or sets the worker that can still be reading stores after a window closes.</summary>
        internal Task? Worker { get; set; }
        internal DateTimeOffset Now { get; init; }
    }
}
