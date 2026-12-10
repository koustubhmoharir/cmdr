using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Execution;

/// <summary>
/// SQL Server (<c>Microsoft.Data.SqlClient</c>): <c>PRINT</c> and low-severity <c>RAISERROR</c> arrive as
/// <see cref="SqlConnection.InfoMessage"/>; rows affected arrive per statement as <see cref="SqlCommand.StatementCompleted"/>;
/// an error carries its batch line in <see cref="SqlException.LineNumber"/>.
/// </summary>
internal sealed class SqlServerExecution : IProviderExecution
{
    /// <inheritdoc />
    public IDisposable SubscribeMessages(DbConnection connection, Action<string> onInfo)
    {
        if (connection is not SqlConnection sqlConnection)
        {
            return ActionDisposable.Nothing;
        }

        void Handle(object? sender, SqlInfoMessageEventArgs e) => onInfo(e.Message);
        sqlConnection.InfoMessage += Handle;
        return new ActionDisposable(() => sqlConnection.InfoMessage -= Handle);
    }

    /// <inheritdoc />
    public IDisposable SubscribeStatementCounts(DbCommand command, Action<long> onCount)
    {
        if (command is not SqlCommand sqlCommand)
        {
            return ActionDisposable.Nothing;
        }

        void Handle(object? sender, StatementCompletedEventArgs e) => onCount(e.RecordCount);
        sqlCommand.StatementCompleted += Handle;
        return new ActionDisposable(() => sqlCommand.StatementCompleted -= Handle);
    }

    /// <inheritdoc />
    /// <remarks>SQL Server reports each statement's count as it completes, so there is nothing to report afterwards.</remarks>
    public void ReportStatementCounts(DbDataReader reader, Action<long> onCount)
    {
    }

    /// <inheritdoc />
    public int? ErrorLine(DbException exception, string sentText)
    {
        if (exception is SqlException sqlException && sqlException.LineNumber > 0)
        {
            return sqlException.LineNumber;
        }

        return null;
    }

    /// <inheritdoc />
    /// <remarks>SqlClient's <see cref="SqlConnection.ServerProcessId"/> is the session id, read from the open connection.</remarks>
    public int? ServerSessionId(DbConnection connection) =>
        connection is SqlConnection { State: System.Data.ConnectionState.Open } sqlConnection && sqlConnection.ServerProcessId > 0
            ? sqlConnection.ServerProcessId
            : null;
}
