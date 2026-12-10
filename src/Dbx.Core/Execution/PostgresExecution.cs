using System.Data.Common;
using System.Globalization;
using Npgsql;

namespace Dbx.Core.Execution;

/// <summary>
/// PostgreSQL (<c>Npgsql</c>): notices arrive as <see cref="NpgsqlConnection.Notice"/>; rows affected are read from the reader's
/// statements once it completes; an error's <see cref="PostgresException.Position"/> is a one-based character offset in the sent text.
/// </summary>
internal sealed class PostgresExecution : IProviderExecution
{
    /// <inheritdoc />
    public IDisposable SubscribeMessages(DbConnection connection, Action<string> onInfo)
    {
        if (connection is not NpgsqlConnection npgsqlConnection)
        {
            return ActionDisposable.Nothing;
        }

        void Handle(object? sender, NpgsqlNoticeEventArgs e) => onInfo(e.Notice.MessageText);
        npgsqlConnection.Notice += Handle;
        return new ActionDisposable(() => npgsqlConnection.Notice -= Handle);
    }

    /// <inheritdoc />
    /// <remarks>Npgsql reports the rows of each statement only after the reader completes, so this subscribes to nothing.</remarks>
    public IDisposable SubscribeStatementCounts(DbCommand command, Action<long> onCount) => ActionDisposable.Nothing;

    /// <inheritdoc />
    /// <remarks>
    /// Only the statements whose command tag carries a row count are reported: INSERT, UPDATE, DELETE, MERGE, COPY, FETCH and
    /// MOVE. A query (SELECT) is shown as its result set, and DDL and SET have no row count to show.
    /// </remarks>
    public void ReportStatementCounts(DbDataReader reader, Action<long> onCount)
    {
        if (reader is not NpgsqlDataReader npgsqlReader)
        {
            return;
        }

        // Statements is marked obsolete in favour of the DbBatch API, which a session's DbCommand does not use. It is still the only
        // reader property that gives the rows of each statement of a text command, and the reader is the one that ran it.
#pragma warning disable CS0618
        foreach (NpgsqlBatchCommand statement in npgsqlReader.Statements)
        {
            if (CountsRows(statement.StatementType))
            {
                onCount(Convert.ToInt64(statement.Rows, CultureInfo.InvariantCulture));
            }
        }
#pragma warning restore CS0618
    }

    /// <inheritdoc />
    /// <remarks>
    /// The line is exact for a text of one statement. PostgreSQL counts the position within the statement that failed, and Npgsql
    /// sends the statements of a text separately: for a text of several statements the line is that of the position in the whole
    /// text, which is wrong for an error in a later statement (observed: an error on line 3 of a four-statement text gave line 2).
    /// The statement's own offset is not available from the exception.
    /// </remarks>
    public int? ErrorLine(DbException exception, string sentText)
    {
        if (exception is PostgresException postgresException && postgresException.Position > 0)
        {
            return SourceLines.LineOf(sentText, postgresException.Position - 1);
        }

        return null;
    }

    /// <inheritdoc />
    /// <remarks>Npgsql's <see cref="NpgsqlConnection.ProcessID"/> is the backend's process id, read from the open connection.</remarks>
    public int? ServerSessionId(DbConnection connection) =>
        connection is NpgsqlConnection { State: System.Data.ConnectionState.Open } npgsqlConnection && npgsqlConnection.ProcessID > 0
            ? npgsqlConnection.ProcessID
            : null;

    private static bool CountsRows(StatementType type) =>
        type is StatementType.Insert or StatementType.Update or StatementType.Delete or StatementType.Merge
            or StatementType.Copy or StatementType.Fetch or StatementType.Move;
}
