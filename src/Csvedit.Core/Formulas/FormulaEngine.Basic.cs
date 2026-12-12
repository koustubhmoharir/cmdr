using Csvedit.Core.Document;

namespace Csvedit.Core.Formulas;

public sealed partial class FormulaEngine
{
    private Dictionary<int, FormulaRules.Rule> _rules = [];
    private readonly Dictionary<int, CsvColumnType> _sampleTypes = [];
    private int[] _liveColumns = [];
    private readonly LinkedList<int> _wanted = [];
    private readonly Dictionary<int, LinkedListNode<int>> _wantedNodes = [];
    private readonly LinkedList<(int Number, FormulaPageJobs.Page Page)> _recent = [];
    private readonly Dictionary<int, LinkedListNode<(int Number, FormulaPageJobs.Page Page)>> _cached = [];
    private readonly HashSet<int> _requestedInView = [];
    private (int Row, int Column, int Width, int Height, int Frozen)? _viewport;
    private long _cacheBytes;
    private bool _dispatchPosted;
    private int? _runningPage;
    private CopyRequest? _pendingCopy;

    /// <summary>Gets a view column's kind and, for a stored column, the classification reason.</summary>
    public FormulaColumnClassification ColumnKind(int formulaId) =>
        _rules.TryGetValue(formulaId, out FormulaRules.Rule? rule) && !rule.Live
            ? new(FormulaColumnKind.Stored, rule.Reason) : new(FormulaColumnKind.Live);

    /// <summary>Starts a new draw demand when the viewport changes, discarding requests from its old position.</summary>
    public void SetPageViewport(int row, int column, int width, int height, int frozen)
    {
        if (_key is not { Mode: FormulaMode.Basic }) return;
        var viewport = (row, column, width, height, frozen);
        if (_viewport == viewport) return;

        _viewport = viewport;
        _requestedInView.Clear();
        _wanted.Clear();
        _wantedNodes.Clear();
    }

    /// <summary>Retains the inferred type even after the first live page has been evicted.</summary>
    public CsvColumnType? PublishedSampleType(int formulaId) =>
        !_disposed && _key is { Mode: FormulaMode.Basic } key && IsCurrent(key) &&
        _sampleTypes.TryGetValue(formulaId, out var type) ? type : null;

    /// <summary>Gets a published value without requesting a page.</summary>
    public bool TryGetPublishedValue(int formulaId, int row, out FormulaValue value)
    {
        value = FormulaValue.Blank;
        if (_disposed || _key is not { } key || !IsCurrent(key) || row < 0) return false;
        return key.Mode == FormulaMode.Basic
            ? TryGetBasicValue(formulaId, row, out value, request: false) : TryGetValue(formulaId, row, out value);
    }

    /// <summary>
    /// Runs a copy consumer on the background worker when the index is complete. The consumer reads zero-based
    /// rows in ascending order, with columns identified by formula ID. At most one copy page is retained.
    /// </summary>
    public Task<string?> CopyLiveAsync(int firstRow, int lastRow, IReadOnlyCollection<int> formulaIds,
        Func<DocumentSnapshot, Func<int, int, FormulaValue>, CancellationToken, string?> consume,
        Action<int, int> progress, CancellationToken cancellation) =>
        CopyBasicAsync(firstRow, lastRow, formulaIds, consume, progress, cancellation);

    /// <summary>
    /// Streams file, live and fresh stored values through one background copy consumer.
    /// The consumer reads file cells from the snapshot and formula cells by ID, in ascending row order.
    /// </summary>
    public Task<string?> CopyBasicAsync(int firstRow, int lastRow, IReadOnlyCollection<int> formulaIds,
        Func<DocumentSnapshot, Func<int, int, FormulaValue>, CancellationToken, string?> consume,
        Action<int, int> progress, CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_key is not { Mode: FormulaMode.Basic } key || !IsCurrent(key))
            throw new InvalidOperationException("A current basic-mode view is required.");

        int[] ids = formulaIds.Distinct().ToArray();
        if (CopyRefusal(ids) is { } refusal) throw new InvalidOperationException(refusal);
        ArgumentOutOfRangeException.ThrowIfNegative(firstRow);
        ArgumentOutOfRangeException.ThrowIfLessThan(lastRow, firstRow);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lastRow, _document.RowCount);
        if (cancellation.IsCancellationRequested) return Task.FromCanceled<string?>(cancellation);
        if (_document.Index.Failure is { } failure) return Task.FromException<string?>(failure);

        _pendingCopy?.Completion.TrySetCanceled();
        var copy = new CopyRequest(key, firstRow, lastRow, ids, consume, progress, cancellation);
        _pendingCopy = copy;
        ScheduleBasic();
        return copy.Completion.Task.WaitAsync(cancellation);
    }

    /// <summary>Checks whether all selected formulas can be copied from current values.</summary>
    private string? CopyRefusal(int[] ids)
    {
        foreach (int id in ids)
        {
            if (!_rules.TryGetValue(id, out FormulaRules.Rule? rule)) return "The formula column is missing.";
            if (rule.Live)
            {
                if (IsStaleDependent(id)) return StaleValuesMessage;
                continue;
            }

            switch (PublishedStoredState(id))
            {
                case StoredFormulaState.Stale: return StaleValuesMessage;
                case StoredFormulaState.NoValues: return NoStoredValuesMessage;
            }
        }
        return null;
    }

    /// <summary>Binds the classification to the current definitions and view.</summary>
    private void ClassifyBasic(JobKey key)
    {
        _rules = key.Mode == FormulaMode.Basic ? FormulaRules.Classify(_document.Formulas, key.Map) : [];
        _liveColumns = key.Map.View.Where(column => column.IsFormula && _rules.GetValueOrDefault(column.Index)?.Live == true)
            .Select(column => column.Index).ToArray();
    }

    /// <summary>Releases cached pages and cancels pending copy work.</summary>
    private void ClearBasic()
    {
        InvalidateBasicPages();
        _pendingCopy?.Completion.TrySetCanceled();
        _pendingCopy = null;
    }

    /// <summary>Clears pages and demand from the previous published values.</summary>
    private void InvalidateBasicPages(bool keepDemand = false)
    {
        _cacheBytes = 0;
        _cached.Clear();
        _sampleTypes.Clear();
        _recent.Clear();
        if (!keepDemand)
        {
            _wanted.Clear();
            _wantedNodes.Clear();
        }
        _viewport = null;
        _requestedInView.Clear();
    }

    /// <summary>Updates the basic state after a key or index change.</summary>
    private void UpdateBasic(bool keyChanged)
    {
        if (keyChanged || State == FormulaEngineState.WaitingForIndex)
        {
            Publish(_wanted.Count > 0 ? FormulaEngineState.Computing : FormulaEngineState.Ready);
        }

        if (_wanted.Count > 0 || _pendingCopy is not null || _pendingStored.Count > 0) ScheduleBasic();
    }

    /// <summary>Returns a cached value or records a page request without doing snapshot work on the draw path.</summary>
    private bool TryGetBasicValue(int id, int row, out FormulaValue value, bool request = true)
    {
        value = FormulaValue.Blank;
        if (row >= _document.RowCount || !_rules.TryGetValue(id, out FormulaRules.Rule? rule)) return false;
        if (rule.Definition.FormulaAt(row) is null) return true;
        if (!rule.Live)
        {
            if (!_stored.TryGetValue(id, out StoredColumn? column)) return false;
            value = column.Values.Read(row);
            return true;
        }

        int number = row / FormulaPageJobs.PageSize;
        if (_cached.TryGetValue(number, out var cached))
        {
            if (request)
            {
                _recent.Remove(cached);
                _recent.AddFirst(cached);
                if (_viewport is not null) _requestedInView.Add(number);
            }

            value = cached.Value.Page.Cell(id, row);
            return value != FormulaValue.Unavailable;
        }

        if (State is FormulaEngineState.Failed or FormulaEngineState.TooCostly or FormulaEngineState.OverBudget)
        {
            value = FormulaValue.NumberError;
            return true;
        }

        if (!request) return false;
        if (_wantedNodes.TryGetValue(number, out LinkedListNode<int>? node))
        {
            _wanted.Remove(node);
            _wanted.AddFirst(node);
        }
        else if ((_viewport is null || _requestedInView.Add(number)) &&
            (_runningPage != number || _running?.Key != _key))
        {
            _wantedNodes.Add(number, _wanted.AddFirst(number));
            // Page demand can occur inside drawing. Notify only when a result is published.
            if (State == FormulaEngineState.Ready) State = FormulaEngineState.Computing;
            ScheduleBasic();
        }

        return false;
    }

    /// <summary>Coalesces draw requests before selecting the most recently wanted page.</summary>
    private void ScheduleBasic()
    {
        if (_disposed || _dispatchPosted || _running is not null || !_document.Index.Complete ||
            (_wanted.Count == 0 && _pendingCopy is null && _pendingStored.Count == 0 && State != FormulaEngineState.Computing)) return;
        _dispatchPosted = true;
        _post(() =>
        {
            _dispatchPosted = false;
            StartBasic();
        });
    }

    /// <summary>Starts the next copy or page on the shared calculation slot.</summary>
    private void StartBasic()
    {
        if (_disposed || _running is not null || _key is not { Mode: FormulaMode.Basic } key || !IsCurrent(key) ||
            !_document.Index.Complete || _document.Index.Failure is not null)
            return;

        if (_pendingStored.Count > 0)
        {
            StartStored(key);
            return;
        }

        Func<int, int, FormulaValue> readStored = CaptureStoredReads();
        if (_pendingCopy is { } copy)
        {
            _pendingCopy = null;
            if (copy.Cancellation.IsCancellationRequested)
            {
                copy.Completion.TrySetCanceled(copy.Cancellation);
            }
            else if (CopyRefusal(copy.Ids) is { } refusal)
            {
                copy.Completion.TrySetException(new InvalidOperationException(refusal));
            }
            else
            {
                int[] live = copy.Ids.Where(id => _rules[id].Live).ToArray();
                StartBasicJob(key, copy.Cancellation,
                    (snapshot, rules, options, job) => ReadCopy(copy, snapshot, rules, live, readStored, options, job),
                    (current, result, error) =>
                    {
                        if (!current || error is OperationCanceledException) copy.Completion.TrySetCanceled();
                        else if (error is not null) copy.Completion.TrySetException(error);
                        else copy.Completion.TrySetResult(result);
                    });
                return;
            }
        }

        if (_wanted.First is not { } node || State != FormulaEngineState.Computing)
        {
            if (State == FormulaEngineState.Computing) Publish(FormulaEngineState.Ready);
            return;
        }

        int number = node.Value;
        _wanted.RemoveFirst();
        _wantedNodes.Remove(number);
        _runningPage = number;
        int first = number * FormulaPageJobs.PageSize;
        int[] columns = _liveColumns;
        StartBasicJob(key, default,
            (snapshot, rules, options, job) => FormulaPageJobs.Evaluate(snapshot, key.Map, rules, first,
                Math.Min(snapshot.RowCount - 1, first + FormulaPageJobs.PageSize - 1), columns, options, job.Cancellation.Token,
                readStored: readStored, now: job.Now),
            (current, page, error) => FinishPage(current, number, page, error));
    }

    /// <summary>Runs background work with captured inputs and completes it on the UI thread.</summary>
    private void StartBasicJob<T>(JobKey key, CancellationToken cancellation,
        Func<DocumentSnapshot, Dictionary<int, FormulaRules.Rule>, DocumentOptions, RunningJob, T> work,
        Action<bool, T?, Exception?> finish, bool stored = false)
    {
        DocumentSnapshot snapshot = _document.Snapshot();
        Dictionary<int, FormulaRules.Rule> rules = _rules;
        DocumentOptions options = _document.Options;
        var job = new RunningJob(key, CancellationTokenSource.CreateLinkedTokenSource(cancellation)) { Now = _calculationTime };
        _running = job;
        _ = Run();

        async Task Run()
        {
            T? result = default;
            Exception? error = null;
            try
            {
                Task<T> worker = Task.Run(() => work(snapshot, rules, options, job), job.Cancellation.Token);
                job.Worker = worker;
                result = await worker.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                error = exception;
            }

            _post(() =>
            {
                bool current = !_disposed && !job.Cancellation.IsCancellationRequested && (stored
                    ? _document.FormulaMode == key.Mode && _document.Formulas.Revision == key.FormulaRevision
                    : _key == key && IsCurrent(key));
                job.Cancellation.Dispose();
                _running = null;
                ReleaseRetiredStores();
                finish(current, result, error);
                if (!_disposed && _key is { } latest && IsCurrent(latest))
                {
                    if (latest.Mode == FormulaMode.Basic) ScheduleBasic();
                    else Update(latest.Map);
                }
            });
        }
    }

    /// <summary>Publishes a page, evicts the least recently used results and requests one redraw.</summary>
    private void FinishPage(bool current, int number, FormulaPageJobs.Page? page, Exception? error)
    {
        _runningPage = null;
        if (!current) return;
        if (page is null)
        {
            _wanted.Clear();
            _wantedNodes.Clear();
            FormulaEngineState state = error switch
            {
                FormulaJobs.WorkLimitException => FormulaEngineState.TooCostly,
                FormulaPageJobs.BudgetExceededException => FormulaEngineState.OverBudget,
                _ => FormulaEngineState.Failed,
            };
            Publish(state, error?.Message);
            return;
        }

        if (number == 0)
        {
            foreach (var (id, values) in page.Values)
                _sampleTypes[id] = FormulaColumnType.InferResults(values).Type;
        }

        _cacheBytes += page.Bytes;
        _cached.Add(number, _recent.AddFirst((number, page)));
        while (_cacheBytes > _document.Options.FormulaResultBudgetBytes && _recent.Last is { } oldest)
        {
            _cacheBytes -= oldest.Value.Page.Bytes;
            _cached.Remove(oldest.Value.Number);
            _recent.RemoveLast();
        }

        State = _wanted.Count == 0 ? FormulaEngineState.Ready : FormulaEngineState.Computing;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Feeds the text serializer with a single page of selected values at a time.</summary>
    private string? ReadCopy(CopyRequest copy, DocumentSnapshot snapshot, Dictionary<int, FormulaRules.Rule> rules,
        int[] live, Func<int, int, FormulaValue> readStored, DocumentOptions options, RunningJob job)
    {
        CancellationToken cancellation = job.Cancellation.Token;
        FormulaPageJobs.Page? page = null;
        int priorPage = -1;
        int firstPage = copy.FirstRow / FormulaPageJobs.PageSize;
        int lastPage = copy.LastRow / FormulaPageJobs.PageSize;
        int pages = lastPage - firstPage + 1;
        return copy.Consume(snapshot, Read, cancellation);

        FormulaValue Read(int id, int row)
        {
            cancellation.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfLessThan(row, copy.FirstRow);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(row, copy.LastRow);
            int number = row / FormulaPageJobs.PageSize;
            if (number != priorPage)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(number, priorPage);
                int first = number * FormulaPageJobs.PageSize;
                page = null;
                if (live.Length > 0)
                {
                    page = FormulaPageJobs.Evaluate(snapshot, copy.Key.Map, rules, Math.Max(first, copy.FirstRow),
                        Math.Min(first + FormulaPageJobs.PageSize - 1, copy.LastRow), live, options, cancellation,
                        readStored: readStored, now: job.Now);
                }
                priorPage = number;
                int done = number - firstPage + 1;
                if (done % Math.Max(1, pages / 100) == 0 || done == pages)
                {
                    _post(() =>
                    {
                        if (!_disposed && ReferenceEquals(_running, job) && _key == copy.Key && IsCurrent(copy.Key) &&
                            !cancellation.IsCancellationRequested)
                            copy.Progress(done, pages);
                    });
                }
            }

            FormulaValue value = rules[id].Live ? page!.Cell(id, row) : readStored(id, row);
            if (value == FormulaValue.Unavailable) throw new InvalidOperationException(NoStoredValuesMessage);
            return value;
        }
    }

    /// <summary>Captures a waiting copy, including its page consumer and UI progress handler.</summary>
    private sealed record CopyRequest(JobKey Key, int FirstRow, int LastRow, int[] Ids,
        Func<DocumentSnapshot, Func<int, int, FormulaValue>, CancellationToken, string?> Consume,
        Action<int, int> Progress, CancellationToken Cancellation)
    {
        /// <summary>Completes on publication, failure or cancellation.</summary>
        internal TaskCompletionSource<string?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
