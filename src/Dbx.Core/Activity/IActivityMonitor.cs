using System.Data.Common;

namespace Dbx.Core.Activity;

/// <summary>
/// The server-side reads and actions of one provider's activity: the sessions, a query cancel and a session kill. A monitor works on an
/// open connection that the caller owns and never closes; it excludes that connection's own session from the sessions it reports. One
/// instance serves every connection of its provider, as a monitor holds no state.
/// </summary>
internal interface IActivityMonitor
{
    /// <summary>True when a session's running query can be cancelled alone (PostgreSQL). False when only the whole session can be killed (SQL Server).</summary>
    bool CanCancelQuery { get; }

    /// <summary>Reads the sessions of the server.</summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="token">Cancels the read.</param>
    /// <exception cref="DbException">The server failed; the caller maps it.</exception>
    Task<ActivitySnapshot> LoadAsync(DbConnection connection, CancellationToken token);

    /// <summary>Cancels the query a session is running, leaving the session connected.</summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="sessionId">The session whose query to cancel.</param>
    /// <param name="token">Cancels the request.</param>
    /// <exception cref="NotSupportedException">The provider cannot cancel one query; see <see cref="CanCancelQuery"/>.</exception>
    /// <exception cref="DbException">The server failed for a reason other than permission; the caller maps it.</exception>
    Task<StopOutcome> CancelQueryAsync(DbConnection connection, int sessionId, CancellationToken token);

    /// <summary>Ends a session and its connection.</summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="sessionId">The session to end.</param>
    /// <param name="token">Cancels the request.</param>
    /// <exception cref="DbException">The server failed for a reason other than permission; the caller maps it.</exception>
    Task<StopOutcome> KillSessionAsync(DbConnection connection, int sessionId, CancellationToken token);
}
