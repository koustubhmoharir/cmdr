using Dbx.Core.Execution;

namespace Dbx.Core.Tests.Execution;

/// <summary>
/// An <see cref="IExecutionSink"/> that records a run's calls, grouped by result set, for assertions. Calls may come from another
/// thread, so the recorder locks.
/// </summary>
internal sealed class ExecutionRecorder : IExecutionSink
{
    private readonly object _lock = new();
    private readonly Dictionary<int, ResultSetRecord> _byIndex = new();
    private readonly List<ExecutionMessage> _messages = new();

    /// <summary>Called from <see cref="Finished"/>, before the run releases its session. Tests use it to start a second run.</summary>
    public Action<ExecutionSummary>? OnFinished { get; set; }

    /// <summary>The result sets, in the order they started.</summary>
    public List<ResultSetRecord> ResultSets { get; } = new();

    /// <summary>The messages, in the order they were sent.</summary>
    public IReadOnlyList<ExecutionMessage> Messages
    {
        get
        {
            lock (_lock)
            {
                return _messages.ToList();
            }
        }
    }

    /// <summary>How many times <see cref="Finished"/> was called. A run calls it once.</summary>
    public int FinishedCount { get; private set; }

    /// <summary>The summary of the last <see cref="Finished"/> call.</summary>
    public ExecutionSummary? Summary { get; private set; }

    /// <inheritdoc />
    public void ResultSetStarted(int index, IReadOnlyList<ResultColumn> columns)
    {
        lock (_lock)
        {
            var record = new ResultSetRecord(index, columns.ToList());
            _byIndex[index] = record;
            ResultSets.Add(record);
        }
    }

    /// <inheritdoc />
    public void RowsAdded(int index, IReadOnlyList<object?[]> rows)
    {
        lock (_lock)
        {
            ResultSetRecord record = _byIndex[index];
            record.BatchSizes.Add(rows.Count);
            record.Rows.AddRange(rows);
        }
    }

    /// <inheritdoc />
    public void ResultSetEnded(int index, long rowCount, bool capped)
    {
        lock (_lock)
        {
            ResultSetRecord record = _byIndex[index];
            record.RowCount = rowCount;
            record.Capped = capped;
            record.Ended = true;
        }
    }

    /// <inheritdoc />
    public void Message(ExecutionMessage message)
    {
        lock (_lock)
        {
            _messages.Add(message);
        }
    }

    /// <inheritdoc />
    public void Finished(ExecutionSummary summary)
    {
        lock (_lock)
        {
            FinishedCount++;
            Summary = summary;
        }

        OnFinished?.Invoke(summary);
    }

    /// <summary>The texts of the messages of one kind.</summary>
    public IReadOnlyList<string> TextsOf(MessageKind kind) =>
        Messages.Where(message => message.Kind == kind).Select(message => message.Text).ToList();

    /// <summary>One result set as the sink received it.</summary>
    public sealed class ResultSetRecord
    {
        /// <summary>Creates the record.</summary>
        public ResultSetRecord(int index, List<ResultColumn> columns)
        {
            Index = index;
            Columns = columns;
        }

        /// <summary>The zero-based index of the result set.</summary>
        public int Index { get; }

        /// <summary>The columns.</summary>
        public List<ResultColumn> Columns { get; }

        /// <summary>The delivered rows, in order.</summary>
        public List<object?[]> Rows { get; } = new();

        /// <summary>The number of rows in each <c>RowsAdded</c> call, in order.</summary>
        public List<int> BatchSizes { get; } = new();

        /// <summary>The rows the reader returned, including those beyond the cap.</summary>
        public long RowCount { get; set; }

        /// <summary>Whether rows beyond the cap were not delivered.</summary>
        public bool Capped { get; set; }

        /// <summary>Whether <c>ResultSetEnded</c> was called.</summary>
        public bool Ended { get; set; }
    }
}
