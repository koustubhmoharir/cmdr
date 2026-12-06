using System.Globalization;
using System.Text;
using Dbx.Core.Execution;

namespace Dbx.Tui;

/// <summary>Where a run is: not started, running, or ended with success, cancellation or an error.</summary>
internal enum RunState
{
    /// <summary>No run has started in the tab.</summary>
    Idle,

    /// <summary>The run has started and has not ended.</summary>
    Running,

    /// <summary>The run ended without an error.</summary>
    Done,

    /// <summary>The run ended because it was cancelled.</summary>
    Cancelled,

    /// <summary>The run ended with an error.</summary>
    Failed,
}

/// <summary>
/// A cursor and a scroll position: the row and the column of the cursor, and the first row and the first column shown. Used by the grid
/// and the messages list of a query tab, which keep their place when the tab is shown again.
/// </summary>
internal sealed class GridPosition
{
    /// <summary>The row of the cursor, zero-based.</summary>
    public int Row { get; set; }

    /// <summary>The column of the cursor, zero-based.</summary>
    public int Column { get; set; }

    /// <summary>The first row shown, zero-based.</summary>
    public int FirstRow { get; set; }

    /// <summary>The first column shown, zero-based. Columns scroll whole, so a cell is shown from its first character.</summary>
    public int FirstColumn { get; set; }

    /// <summary>
    /// The number of leading columns that are frozen (columns 0 to this number minus one), or 0 for none. They stay on the screen while the other
    /// columns scroll. When it is positive, <see cref="FirstColumn"/> is never inside the frozen columns.
    /// </summary>
    public int FrozenColumns { get; set; }
}

/// <summary>
/// One result set of a run: its columns, the rows delivered so far, the number of rows the reader returned and whether the rows beyond
/// the row cap were left out. Pure.
/// </summary>
internal sealed class ResultSetData
{
    private readonly List<object?[]> _rows = [];
    private readonly HashSet<int> _selected = [];
    private GridLayout? _layout;

    /// <summary>Creates an empty result set with its columns.</summary>
    /// <param name="columns">The columns, in order.</param>
    public ResultSetData(IReadOnlyList<ResultColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        Columns = columns;
    }

    /// <summary>The columns, in order.</summary>
    public IReadOnlyList<ResultColumn> Columns { get; }

    /// <summary>The rows delivered so far. A row has one value per column; a null value is NULL.</summary>
    public IReadOnlyList<object?[]> Rows => _rows;

    /// <summary>The number of rows the reader returned, including those beyond the row cap. Known once the result set has ended.</summary>
    public long RowCount { get; private set; }

    /// <summary>True when rows beyond the row cap were not delivered.</summary>
    public bool Capped { get; private set; }

    /// <summary>The cursor and scroll of the grid showing this result set. It is kept while the tab is shown.</summary>
    public GridPosition Position { get; } = new();

    /// <summary>The layout of the grid for the rows delivered so far. Made again when rows are added.</summary>
    public GridLayout Layout => _layout ??= new GridLayout(Columns, _rows);

    /// <summary>The indexes of the selected columns, in no order. Empty until a column is selected.</summary>
    public IReadOnlySet<int> SelectedColumns => _selected;

    /// <summary>Whether every column is selected. False for a result set with no columns.</summary>
    public bool AllColumnsSelected => Columns.Count > 0 && _selected.Count == Columns.Count;

    /// <summary>
    /// The columns a search covers, in column order: the selected columns, or every column when none is selected. Read at each use, since the
    /// selection can change while a search is open.
    /// </summary>
    public IReadOnlyList<int> SearchColumns => _selected.Count == 0
        ? Enumerable.Range(0, Columns.Count).ToList()
        : _selected.Order().ToList();

    /// <summary>Whether a column is in the scope of a search: every column when none is selected, otherwise the selected ones.</summary>
    /// <param name="column">The column, zero-based.</param>
    public bool InSearchScope(int column) => _selected.Count == 0 || _selected.Contains(column);

    /// <summary>Selects a column that is not selected, or clears the selection of one that is.</summary>
    /// <param name="column">The column, zero-based.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> is not a column of the result set.</exception>
    public void ToggleColumn(int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, Columns.Count);
        if (!_selected.Remove(column))
        {
            _selected.Add(column);
        }
    }

    /// <summary>Selects every column, unless all of them are selected already: then the selection is cleared.</summary>
    public void ToggleAllColumns()
    {
        if (AllColumnsSelected)
        {
            _selected.Clear();
            return;
        }

        _selected.UnionWith(Enumerable.Range(0, Columns.Count));
    }

    /// <summary>Adds a batch of rows.</summary>
    /// <param name="rows">The rows of the batch.</param>
    internal void AddRows(IReadOnlyList<object?[]> rows)
    {
        _rows.AddRange(rows);
        _layout = null;
    }

    /// <summary>Records the end of the result set.</summary>
    /// <param name="rowCount">The number of rows the reader returned.</param>
    /// <param name="capped">True when rows beyond the row cap were not delivered.</param>
    internal void End(long rowCount, bool capped)
    {
        RowCount = rowCount;
        Capped = capped;
    }
}

/// <summary>
/// The results of one query tab: the result sets and the messages of its latest run, the summary and the state of the run, and the
/// selected sub-tab. The tabs are the result sets in order, then Messages, which is present once a run has started. A run clears the
/// previous results. Pure: it is fed by the window's sink and has no view.
/// </summary>
/// <remarks>
/// The selection: a run that starts selects Messages (the only tab until a result set arrives); the first result set of a run selects
/// Result 1. A run that fails before any result set keeps Messages selected. A user's choice holds until the next run.
/// </remarks>
internal sealed class QueryResults
{
    /// <summary>The row cap of a run when the session has none set. The status of a capped result set shows it.</summary>
    public const int DefaultRowCap = 10_000;

    private readonly List<ResultSetData> _sets = [];
    private readonly List<ExecutionMessage> _messages = [];
    private int _selectedResult = -1;
    private bool _messagesSelected;

    /// <summary>Creates the results of a query tab, with no run.</summary>
    /// <param name="rowCap">The row cap of the runs, shown in the status of a capped result set.</param>
    public QueryResults(int rowCap = DefaultRowCap)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowCap);
        RowCap = rowCap;
    }

    /// <summary>The row cap of the runs.</summary>
    public int RowCap { get; }

    /// <summary>The number of the latest run, counting from 1; 0 before the first run. Callbacks of an older run carry an older number.</summary>
    public int Run { get; private set; }

    /// <summary>The state of the latest run.</summary>
    public RunState State { get; private set; } = RunState.Idle;

    /// <summary>When the latest run started, on the clock the window reads.</summary>
    public TimeSpan StartedAt { get; private set; }

    /// <summary>The summary of the latest run, or null while it runs or before the first run.</summary>
    public ExecutionSummary? Summary { get; private set; }

    /// <summary>The result sets of the latest run, in order.</summary>
    public IReadOnlyList<ResultSetData> ResultSets => _sets;

    /// <summary>The messages of the latest run, in order.</summary>
    public IReadOnlyList<ExecutionMessage> Messages => _messages;

    /// <summary>The cursor and scroll of the messages list.</summary>
    public GridPosition MessagePosition { get; } = new();

    /// <summary>Whether a run has started in the tab.</summary>
    public bool HasRun => Run > 0;

    /// <summary>Whether the latest run is running.</summary>
    public bool Running => State == RunState.Running;

    /// <summary>The index of the Messages tab: after the result sets.</summary>
    public int MessagesTab => _sets.Count;

    /// <summary>The number of tabs: the result sets and Messages once a run has started; none before.</summary>
    public int TabCount => HasRun ? _sets.Count + 1 : 0;

    /// <summary>The index of the selected tab, or -1 when no run has started.</summary>
    public int SelectedTab => !HasRun ? -1 : _messagesSelected ? MessagesTab : _selectedResult;

    /// <summary>Whether the Messages tab is selected.</summary>
    public bool MessagesSelected => HasRun && _messagesSelected;

    /// <summary>
    /// The result set that was selected last. It stays the one remembered while Messages is selected, so that Tab returns to it; -1 when the
    /// latest run has no result sets.
    /// </summary>
    public int LastResultTab => _selectedResult;

    /// <summary>Starts a run: the previous results and messages are cleared, and Messages is selected.</summary>
    /// <param name="startedAt">When the run started, on the window's clock.</param>
    public void Start(TimeSpan startedAt)
    {
        Run++;
        State = RunState.Running;
        StartedAt = startedAt;
        Summary = null;
        _sets.Clear();
        _messages.Clear();
        MessagePosition.Row = 0;
        MessagePosition.FirstRow = 0;
        _selectedResult = -1;
        _messagesSelected = true;
    }

    /// <summary>A result set has started. The first one of a run is selected.</summary>
    /// <param name="index">The index of the result set; the next one after those started.</param>
    /// <param name="columns">The columns.</param>
    /// <exception cref="InvalidOperationException">The index is not the next one, or no run is running.</exception>
    public void ResultSetStarted(int index, IReadOnlyList<ResultColumn> columns)
    {
        if (index != _sets.Count)
        {
            throw new InvalidOperationException($"result set {index} started after {_sets.Count} result sets");
        }

        _sets.Add(new ResultSetData(columns));
        if (index == 0)
        {
            _selectedResult = 0;
            _messagesSelected = false;
        }
    }

    /// <summary>Adds rows to a result set.</summary>
    /// <param name="index">The index of the result set.</param>
    /// <param name="rows">The rows of the batch.</param>
    /// <exception cref="ArgumentOutOfRangeException">The result set has not started.</exception>
    public void RowsAdded(int index, IReadOnlyList<object?[]> rows)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _sets.Count);
        _sets[index].AddRows(rows);
    }

    /// <summary>A result set has ended.</summary>
    /// <param name="index">The index of the result set.</param>
    /// <param name="rowCount">The number of rows the reader returned.</param>
    /// <param name="capped">True when rows beyond the row cap were not delivered.</param>
    /// <exception cref="ArgumentOutOfRangeException">The result set has not started.</exception>
    public void ResultSetEnded(int index, long rowCount, bool capped)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _sets.Count);
        _sets[index].End(rowCount, capped);
    }

    /// <summary>Adds a message.</summary>
    /// <param name="message">The message.</param>
    public void Message(ExecutionMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _messages.Add(message);
    }

    /// <summary>The run has ended.</summary>
    /// <param name="summary">How it ended.</param>
    public void Finish(ExecutionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Summary = summary;
        State = summary.Cancelled ? RunState.Cancelled : summary.Error is not null ? RunState.Failed : RunState.Done;
    }

    /// <summary>Selects a tab: a result set by its index, or <see cref="MessagesTab"/>. Does nothing before a run.</summary>
    /// <param name="tab">The index of the tab.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tab"/> is not a tab.</exception>
    public void SelectTab(int tab)
    {
        if (!HasRun)
        {
            return;
        }

        if (tab == MessagesTab)
        {
            _messagesSelected = true;
            return;
        }

        if (tab < 0 || tab >= _sets.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(tab), tab, "There is no results tab at this index.");
        }

        _selectedResult = tab;
        _messagesSelected = false;
    }

    /// <summary>Selects the next tab, wrapping from Messages to Result 1.</summary>
    public void SelectNextTab()
    {
        if (TabCount > 0)
        {
            SelectTab((SelectedTab + 1) % TabCount);
        }
    }

    /// <summary>Selects the previous tab, wrapping from Result 1 to Messages.</summary>
    public void SelectPreviousTab()
    {
        if (TabCount > 0)
        {
            SelectTab((SelectedTab - 1 + TabCount) % TabCount);
        }
    }
}

/// <summary>
/// The status text at the right end of the results divider. While a run runs it is <c>Running… &lt;s&gt; s</c> for whole seconds; afterwards a
/// result set shows its rows and the run's time (<c>1 row · 0.12 s</c>, <c>first 10 000 of 12 345 rows · 0.50 s</c>) and Messages shows the outcome
/// (<c>Done · 0.12 s</c>, <c>Cancelled · 0.12 s</c>, <c>Error · 0.12 s</c>). Numbers are invariant, with a plain space every three digits.
/// Pure.
/// </summary>
internal static class ResultsStatus
{
    /// <summary>The status of a tab of the results at a time.</summary>
    /// <param name="results">The results of the query tab.</param>
    /// <param name="tab">The selected tab, or -1.</param>
    /// <param name="now">The time on the window's clock, used while the run runs.</param>
    /// <returns>The text, or an empty string when there is nothing to show.</returns>
    public static string Text(QueryResults results, int tab, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (!results.HasRun)
        {
            return string.Empty;
        }

        if (results.Running)
        {
            long seconds = Math.Max(0, (long)Math.Floor((now - results.StartedAt).TotalSeconds));
            return "Running… " + seconds.ToString(CultureInfo.InvariantCulture) + " s";
        }

        string time = Seconds(results.Summary?.Elapsed ?? TimeSpan.Zero);
        if (tab == results.MessagesTab)
        {
            return results.State switch
            {
                RunState.Done => "Done · " + time,
                RunState.Cancelled => "Cancelled · " + time,
                _ => "Error · " + time,
            };
        }

        if (tab < 0 || tab >= results.ResultSets.Count)
        {
            return string.Empty;
        }

        ResultSetData set = results.ResultSets[tab];
        string rows = set.Capped
            ? "first " + Group(results.RowCap) + " of " + Group(set.RowCount) + " rows"
            : set.RowCount == 1 ? "1 row" : Group(set.RowCount) + " rows";
        return rows + " · " + time;
    }

    /// <summary>A time in seconds with two decimals, invariant: <c>0.12 s</c>.</summary>
    /// <param name="elapsed">The time.</param>
    public static string Seconds(TimeSpan elapsed) => elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";

    /// <summary>A count with a plain space every three digits, invariant: <c>10 000</c>.</summary>
    /// <param name="count">The count, zero or more.</param>
    public static string Group(long count)
    {
        string digits = count.ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder(digits.Length + digits.Length / 3);
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0)
            {
                text.Append(' ');
            }

            text.Append(digits[i]);
        }

        return text.ToString();
    }
}
