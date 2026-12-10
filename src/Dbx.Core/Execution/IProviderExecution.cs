using System.Data.Common;

namespace Dbx.Core.Execution;

/// <summary>
/// What a provider reports beyond the common ADO.NET surface: server messages, rows affected per statement and the position of an
/// error. One implementation per provider, chosen by <see cref="ProviderExecutions.For"/>; the session does not test for provider
/// types itself.
/// </summary>
internal interface IProviderExecution
{
    /// <summary>
    /// Subscribes to the server messages of a connection (SQL Server <c>PRINT</c> and low-severity <c>RAISERROR</c>, PostgreSQL
    /// notices).
    /// </summary>
    /// <param name="connection">The connection, as opened.</param>
    /// <param name="onInfo">Receives the text of each message.</param>
    /// <returns>Removes the subscription.</returns>
    IDisposable SubscribeMessages(DbConnection connection, Action<string> onInfo);

    /// <summary>
    /// Subscribes to the rows affected by each statement while the command runs (SQL Server). A provider that reports them only
    /// after the reader completes returns a no-op subscription.
    /// </summary>
    /// <param name="command">The command about to run.</param>
    /// <param name="onCount">Receives the rows affected by one statement; a negative count means the statement has none.</param>
    /// <returns>Removes the subscription.</returns>
    IDisposable SubscribeStatementCounts(DbCommand command, Action<long> onCount);

    /// <summary>
    /// Reports the rows affected by the statements of a batch once its reader has completed (PostgreSQL). A provider that reports them
    /// while the command runs does nothing here.
    /// </summary>
    /// <param name="reader">The reader, completed but not yet closed.</param>
    /// <param name="onCount">Receives the rows affected by one statement, in statement order.</param>
    void ReportStatementCounts(DbDataReader reader, Action<long> onCount);

    /// <summary>The one-based line of an error in the text that was sent, or null when the error has no position.</summary>
    /// <param name="exception">The provider's exception.</param>
    /// <param name="sentText">The SQL text that was sent for the command.</param>
    int? ErrorLine(DbException exception, string sentText);

    /// <summary>
    /// The server's id of an open connection: the session id (SQL Server <c>SPID</c>) or the backend process id (PostgreSQL). Null for a
    /// provider that has none, and for a connection that is not open. Makes no round trip to the server.
    /// </summary>
    /// <param name="connection">The connection, as opened.</param>
    int? ServerSessionId(DbConnection connection);
}
