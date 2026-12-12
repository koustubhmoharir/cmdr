using Csvedit.Core.Document;
using Shared.Core;

namespace Csvedit.Core.Formulas;

/// <summary>The availability of a basic-mode stored formula column.</summary>
public enum StoredFormulaState
{
    /// <summary>No values have been published. A restored column should be shown as stale.</summary>
    NoValues,
    /// <summary>A calculation for the column is pending or running.</summary>
    Computing,
    /// <summary>Values match the current definition and structure.</summary>
    Fresh,
    /// <summary>Values were calculated for an earlier definition or structure.</summary>
    Stale,
}

public sealed partial class FormulaEngine
{
    /// <summary>The copy refusal for columns with stale results or stale stored dependencies.</summary>
    public const string StaleValuesMessage = "Values are stale: F9 recalculates";

    /// <summary>The copy refusal when a stored column has no results yet.</summary>
    public const string NoStoredValuesMessage = "No stored values: F9 recalculates";

    private readonly Dictionary<int, StoredColumn> _stored = [];
    private readonly List<FormulaColumnStore> _retiredStores = [];
    private readonly FormulaColumnStore.PageCache _storeCache;
    private readonly long _storeBudget;
    private HashSet<int> _pendingStored = [];
    private HashSet<int>? _activeStored;

    /// <summary>Gets the completed and total formula rows of the current stored calculation.</summary>
    public (long RowsDone, long TotalRows)? StoredProgress { get; private set; }

    /// <summary>Gets the most recent stored-calculation failure or recalculation refusal.</summary>
    public string? StoredMessage { get; private set; }

    /// <summary>Gets the state of a stored column. While computing, previously published values remain readable.</summary>
    public StoredFormulaState StoredState(int formulaId)
    {
        if (_pendingStored.Contains(formulaId) ||
            (_activeStored?.Contains(formulaId) == true && _running?.Cancellation.IsCancellationRequested == false))
            return StoredFormulaState.Computing;
        return PublishedStoredState(formulaId);
    }

    /// <summary>Reports whether a live column directly or transitively reads a stale or unavailable stored column.</summary>
    public bool IsStaleDependent(int formulaId)
    {
        if (_key is not { Mode: FormulaMode.Basic } || _rules.GetValueOrDefault(formulaId)?.Live != true) return false;
        var seen = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(formulaId);
        while (pending.TryPop(out int id))
        {
            if (!seen.Add(id)) continue;
            if (!_rules.TryGetValue(id, out FormulaRules.Rule? rule)) continue;
            if (!rule.Live)
            {
                if (PublishedStoredState(id) != StoredFormulaState.Fresh) return true;
                continue;
            }

            foreach (FormulaRules.RowWindow window in rule.Windows)
            {
                if (window.Column.IsFormula) pending.Push(window.Column.Index);
            }
        }
        return false;
    }

    /// <summary>Requests calculation of all stored columns. See <see cref="StoredMessage"/> on refusal.</summary>
    public bool Recalculate() => Recalculate(out _);

    /// <summary>Requests calculation of all stored columns and returns a reason if the request is refused.</summary>
    public bool Recalculate(out string? reason)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        reason = _document.FormulaMode == FormulaMode.Full ? "Not needed in full mode" :
            _document.Formulas.Columns.IsEmpty ? "There are no stored columns" :
            _key is not { } key || !IsCurrent(key) ? "A current basic-mode view is required." :
            !_rules.Values.Any(rule => !rule.Live) ? "There are no stored columns" :
            _document.Index.Failure?.Message;
        StoredMessage = reason;
        if (reason is not null) return false;

        StopStored();
        _calculationTime = DateTimeOffset.Now;
        _pendingStored.UnionWith(_rules.Where(pair => !pair.Value.Live).Select(pair => pair.Key));
        StoredProgress = (0, 0);
        ScheduleBasic();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Cancels queued or running stored evaluation, retaining the previously published values.</summary>
    public void CancelStored()
    {
        if (_pendingStored.Count == 0 && StoredProgress is null) return;
        StopStored();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gets the state of the published store independently of any replacement in progress.</summary>
    private StoredFormulaState PublishedStoredState(int id)
    {
        if (!_stored.TryGetValue(id, out StoredColumn? published)) return StoredFormulaState.NoValues;
        return published.StructureVersion == _document.StructureVersion &&
            published.DefinitionsValid
            ? StoredFormulaState.Fresh : StoredFormulaState.Stale;
    }

    /// <summary>Removes obsolete stores and queues columns changed by an explicit formula commit.</summary>
    private bool SynchronizeStored(Dictionary<int, FormulaRules.Rule> previous, JobKey? oldKey, JobKey key)
    {
        bool changed = false;
        bool typeChange = oldKey is { } prior && ReferenceEquals(prior.Map.View, key.Map.View) && prior.Map != key.Map;
        bool explicitCommit = ReferenceEquals(_document.Formulas, _document.LastCommittedFormulas);
        bool restoredDefinitions = !explicitCommit && oldKey?.FormulaRevision != key.FormulaRevision &&
            oldKey?.StructureVersion == key.StructureVersion;
        var interrupted = new HashSet<int>(_pendingStored);
        if (_activeStored is { } active && _running?.Cancellation.IsCancellationRequested == false)
            interrupted.UnionWith(active);
        if (typeChange || oldKey?.FormulaRevision != key.FormulaRevision || oldKey?.Mode != key.Mode)
        {
            changed = interrupted.Count != 0 || StoredMessage is not null;
            StopStored();
            StoredMessage = null;
        }

        foreach (int id in _stored.Keys.ToArray())
        {
            StoredColumn stored = _stored[id];
            stored.DefinitionsValid = DefinitionsMatch(stored.Definitions, _rules, stored.Map, key.Map);
            if (_rules.TryGetValue(id, out FormulaRules.Rule? rule) && !rule.Live &&
                (!restoredDefinitions || PublishedStoredState(id) == StoredFormulaState.Fresh))
                continue;
            ReleaseStore(_stored[id].Values);
            _stored.Remove(id);
            changed = true;
        }

        if (key.Mode == FormulaMode.Basic && oldKey?.FormulaRevision != key.FormulaRevision && explicitCommit)
        {
            foreach ((int id, FormulaRules.Rule rule) in _rules)
            {
                if (rule.Live) continue;
                FormulaRules.Rule? oldRule = previous.GetValueOrDefault(id);
                if (oldRule is null || oldRule.Live || DependenciesChanged(id, previous, _rules, oldKey?.Map, key.Map) ||
                    interrupted.Contains(id))
                    _pendingStored.Add(id);
            }
            if (_pendingStored.Count > 0) StoredProgress = (0, 0);
            changed |= _pendingStored.Count > 0;
        }

        if (typeChange && key.Mode == FormulaMode.Basic)
        {
            _pendingStored.UnionWith(_rules.Where(p => !p.Value.Live).Select(p => p.Key));
            changed = true;
        }

        changed |= _pendingStored.RemoveWhere(id => _rules.GetValueOrDefault(id)?.Live != false) > 0;
        if (_pendingStored.Count == 0 && _activeStored is null) StoredProgress = null;
        return changed;
    }

    /// <summary>Cancels stored work without notifying listeners.</summary>
    private void StopStored()
    {
        _pendingStored.Clear();
        if (_activeStored is not null) _running?.Cancellation.Cancel();
        StoredProgress = null;
    }

    /// <summary>Captures stores and structure for the requested evaluation on the shared calculation slot.</summary>
    private void StartStored(JobKey key)
    {
        HashSet<int> ids = _pendingStored;
        _pendingStored = [];
        _activeStored = ids;
        Dictionary<int, FormulaRules.Rule> rules = _rules;
        long structure = _document.StructureVersion;
        FileStat? stat = _document.CaptureFormulaBaseStat();
        long bytesLeft = _storeBudget - _stored.Values.Sum(column => column.Values.MemoryBytes);
        Func<int, int, FormulaValue> readStored = CaptureStoredReads();
        StartBasicJob(key, default, (snapshot, _, options, job) => new PendingStores(FormulaStoredJobs.Evaluate(
            snapshot, key.Map, rules, ids, readStored, bytesLeft,
            budget => new FormulaColumnStore(budget, _document.CreateFormulaTempFile, _document.ChangeFormulaTempBytes, _storeCache),
            options.FormulaWorkLimit, (done, total) => PostStoredProgress(job, done, total),
            job.Cancellation.Token, job.Now), job.Cancellation.Token),
            (current, result, error) => FinishStored(current, result?.Take(), error, rules, structure, stat), stored: true);
    }

    /// <summary>Posts progress as long as the same stored request is active.</summary>
    private void PostStoredProgress(RunningJob job, long done, long total) => _post(() =>
    {
        if (_disposed || !ReferenceEquals(_running, job) || job.Cancellation.IsCancellationRequested ||
            job.Key.FormulaRevision != _document.Formulas.Revision || job.Key.Mode != _document.FormulaMode) return;
        StoredProgress = (done, total);
        Changed?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Checks the original file, then replaces all requested stores in one UI-thread publication.</summary>
    private void FinishStored(bool current, Dictionary<int, FormulaColumnStore>? result, Exception? error,
        Dictionary<int, FormulaRules.Rule> rules, long structure, FileStat? stat)
    {
        _activeStored = null;
        if (_pendingStored.Count == 0) StoredProgress = null;
        if (result is not null && result.Keys.Any(id => _rules.GetValueOrDefault(id)?.Live != false)) current = false;
        if (current && result is not null)
        {
            try
            {
                _document.CheckFormulaBaseStat(stat);
            }
            catch (Exception exception) when (exception is FileChangedException or IOException or UnauthorizedAccessException)
            {
                error = exception;
            }
        }

        if (current && result is not null && error is null)
        {
            foreach ((int id, FormulaColumnStore values) in result)
            {
                if (_stored.Remove(id, out StoredColumn? old)) ReleaseStore(old.Values);
                _stored.Add(id, new(values, structure, _key!.Value.Map,
                    DependencyDefinitions(id, rules, _key.Value.Map)));
            }
            _document.EnforceDisk();
            InvalidateBasicPages(keepDemand: true);
            if (_key is { } key && IsCurrent(key))
            {
                State = _wanted.Count > 0 ? FormulaEngineState.Computing : FormulaEngineState.Ready;
                Message = null;
            }
        }
        else if (result is not null)
        {
            DisposeStores(result.Values);
        }

        if (current) StoredMessage = error?.Message;
        if (!_disposed) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Captures stable store references for the single background worker.</summary>
    private Func<int, int, FormulaValue> CaptureStoredReads()
    {
        var stores = new Dictionary<int, StoredColumn>(_stored);
        var rules = _rules;
        return (id, row) => rules.TryGetValue(id, out FormulaRules.Rule? rule) && rule.Definition.FormulaAt(row) is null
            ? FormulaValue.Blank : stores.TryGetValue(id, out StoredColumn? column)
                ? column.Values.Read(row) : FormulaValue.Unavailable;
    }

    /// <summary>Disposes a store immediately or defers it until the background worker has exited.</summary>
    private void ReleaseStore(FormulaColumnStore store)
    {
        if (_running is null) store.Dispose();
        else _retiredStores.Add(store);
    }

    /// <summary>Releases stores whose last possible reader has exited.</summary>
    private void ReleaseRetiredStores()
    {
        DisposeStores(_retiredStores);
        _retiredStores.Clear();
    }

    /// <summary>Releases retired stores after the worker exits even if the UI no longer runs posted actions.</summary>
    private void ReleaseRetiredStoresOnClose()
    {
        if (_running?.Worker is not { IsCompleted: false } worker)
        {
            ReleaseRetiredStores();
            return;
        }

        FormulaColumnStore[] stores = _retiredStores.ToArray();
        _retiredStores.Clear();
        _ = worker.ContinueWith(_ => DisposeStores(stores), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Releases a set of stores whose ownership has ended.</summary>
    private static void DisposeStores(IEnumerable<FormulaColumnStore> stores)
    {
        foreach (FormulaColumnStore store in stores) store.Dispose();
    }

    /// <summary>Owns finished stores until publication or cancellation, even if the UI dispatch queue stops.</summary>
    private sealed class PendingStores
    {
        private Dictionary<int, FormulaColumnStore>? _stores;

        /// <summary>Registers cleanup before handing the result to the UI thread.</summary>
        internal PendingStores(Dictionary<int, FormulaColumnStore> stores, CancellationToken cancellation)
        {
            _stores = stores;
            cancellation.Register(static state =>
            {
                if (((PendingStores)state!).Take() is { } owned) DisposeStores(owned.Values);
            }, this);
        }

        /// <summary>Transfers ownership to the caller once.</summary>
        internal Dictionary<int, FormulaColumnStore>? Take() => Interlocked.Exchange(ref _stores, null);
    }

    /// <summary>Captures the definitions that can affect a stored result, including indirect dependencies.</summary>
    private static Dictionary<int, FormulaRanges> DependencyDefinitions(int id,
        Dictionary<int, FormulaRules.Rule> rules, ColumnMap map)
    {
        var result = new Dictionary<int, FormulaRanges>();
        var pending = new Stack<int>();
        pending.Push(id);
        while (pending.TryPop(out int current))
        {
            if (result.ContainsKey(current) || !rules.TryGetValue(current, out FormulaRules.Rule? rule)) continue;
            result.Add(current, rule.Definition.Ranges);
            foreach (int dependency in FormulaRules.FormulaDependencies(rule.Definition, map)) pending.Push(dependency);
        }
        return result;
    }

    private static bool DependenciesChanged(int id, Dictionary<int, FormulaRules.Rule> previous,
        Dictionary<int, FormulaRules.Rule> current, ColumnMap? oldMap, ColumnMap map)
    {
        if (oldMap is null) return true;
        var oldDefinitions = DependencyDefinitions(id, previous, oldMap);
        var definitions = DependencyDefinitions(id, current, map);
        return oldDefinitions.Count != definitions.Count || !DefinitionsMatch(oldDefinitions, current, oldMap, map);
    }

    private static bool DefinitionsMatch(Dictionary<int, FormulaRanges> definitions,
        Dictionary<int, FormulaRules.Rule> rules, ColumnMap oldMap, ColumnMap map)
    {
        foreach ((int id, FormulaRanges ranges) in definitions)
        {
            if (!rules.TryGetValue(id, out FormulaRules.Rule? rule) || !ReferenceEquals(ranges, rule.Definition.Ranges))
                return false;
            var pending = new Stack<FormulaNode>();
            foreach (FormulaRange range in ranges) pending.Push(range.Formula.Root);
            while (pending.TryPop(out FormulaNode? node))
            {
                if (node is ReferenceNode reference)
                {
                    ColumnId target = reference.Endpoint.Column;
                    if ((oldMap.ViewOf(target) < 0) != (map.ViewOf(target) < 0)) return false;
                }
                else if (node is RangeNode range)
                {
                    int oldFirst = oldMap.ViewOf(range.First.Column), oldLast = oldMap.ViewOf(range.Last.Column);
                    int first = map.ViewOf(range.First.Column), last = map.ViewOf(range.Last.Column);
                    if (oldFirst < 0 || oldLast < 0 || first < 0 || last < 0)
                    {
                        if ((oldFirst < 0 || oldLast < 0) != (first < 0 || last < 0)) return false;
                    }
                    else
                    {
                        int oldLo = Math.Min(oldFirst, oldLast), lo = Math.Min(first, last);
                        int count = Math.Abs(oldFirst - oldLast) + 1;
                        if (count != Math.Abs(first - last) + 1) return false;
                        for (int i = 0; i < count; i++) if (oldMap[oldLo + i] != map[lo + i]) return false;
                    }
                }
                else node.PushChildren(pending);
            }
        }
        return true;
    }

    /// <summary>A published column with the structure and definitions used to compute it.</summary>
    private sealed record StoredColumn(FormulaColumnStore Values, long StructureVersion, ColumnMap Map,
        Dictionary<int, FormulaRanges> Definitions)
    {
        internal bool DefinitionsValid { get; set; } = true;
    }
}
