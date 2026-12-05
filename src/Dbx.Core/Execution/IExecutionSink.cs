namespace Dbx.Core.Execution;

/// <summary>
/// Receives what a <see cref="QuerySession"/> run produces. The session makes the calls in order, one at a time, possibly on a
/// background thread; a sink that drives UI state marshals them to the UI thread itself.
/// </summary>
/// <remarks>
/// The index of a result set counts the result sets that have columns, from zero, in the order the batch produced them. A
/// result set without columns (a statement that is not a query) produces no result-set calls. Every run ends with exactly one
/// <see cref="Finished"/> call.
/// </remarks>
public interface IExecutionSink
{
    /// <summary>A result set with columns has started.</summary>
    /// <param name="index">The zero-based index of the result set in the run.</param>
    /// <param name="columns">The columns, in order.</param>
    void ResultSetStarted(int index, IReadOnlyList<ResultColumn> columns);

    /// <summary>Rows of a result set, in batches of up to 200 rows. Values are as the reader returns them, with DBNull as null.</summary>
    /// <param name="index">The zero-based index of the result set in the run.</param>
    /// <param name="rows">The rows of this batch; each row has one value per column.</param>
    void RowsAdded(int index, IReadOnlyList<object?[]> rows);

    /// <summary>A result set has ended.</summary>
    /// <param name="index">The zero-based index of the result set in the run.</param>
    /// <param name="rowCount">The number of rows the reader returned, including those beyond the row cap.</param>
    /// <param name="capped">True when the rows beyond the row cap were not delivered.</param>
    void ResultSetEnded(int index, long rowCount, bool capped);

    /// <summary>A message for the messages tab: rows affected, a server message, or an error.</summary>
    /// <param name="message">The message.</param>
    void Message(ExecutionMessage message);

    /// <summary>The run has ended, with success, cancellation or an error. Called once per run, last.</summary>
    /// <param name="summary">How the run ended.</param>
    void Finished(ExecutionSummary summary);
}
