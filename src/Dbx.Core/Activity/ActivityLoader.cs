using System.Data;
using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Connections;

namespace Dbx.Core.Activity;

/// <summary>
/// Reads the sessions of a database server, and cancels a query or kills a session, through the activity monitor of the connection's
/// provider (<see cref="ActivityMonitors"/>). Each call opens its own connection through the shared <see cref="ConnectionOpener"/> and
/// closes it when done, so the activity never uses a query tab's session.
/// </summary>
/// <remarks>
/// Errors: cancellation is <see cref="OperationCanceledException"/>; a provider error is a <see cref="DbxException"/> naming the
/// connection, never its connection string. A permission refusal of a cancel or kill is a <see cref="StopOutcome"/>, not an error. A
/// connection that cannot be opened is the opener's <see cref="DbxException"/>. A provider with no activity view is a
/// <see cref="NotSupportedException"/>; the UI checks <see cref="Supports"/> first.
/// </remarks>
public sealed class ActivityLoader
{
    // Attempts at one operation when the pool hands out ended connections; the pool drops one per failed attempt.
    private const int MaxAttempts = 3;

    private readonly ConnectionOpener opener;

    /// <summary>Creates a loader.</summary>
    /// <param name="opener">Opens the connections; shared with the query sessions of the configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="opener"/> is null.</exception>
    public ActivityLoader(ConnectionOpener opener)
    {
        ArgumentNullException.ThrowIfNull(opener);
        this.opener = opener;
    }

    /// <summary>True when the connection's provider has an activity view. Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is null.</exception>
    public bool Supports(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return ActivityMonitors.Supports(spec.ProviderInfo);
    }

    /// <summary>
    /// True when a single session's query can be cancelled on the connection's provider (PostgreSQL). False for a provider without an
    /// activity view, and for SQL Server, where only the whole session can be killed. Opens no connection.
    /// </summary>
    /// <param name="spec">The connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is null.</exception>
    public bool CanCancelQuery(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return ActivityMonitors.For(spec.ProviderInfo) is { CanCancelQuery: true };
    }

    /// <summary>Reads the sessions of the connection's server.</summary>
    /// <param name="spec">The connection whose server to read.</param>
    /// <param name="token">Cancels the load.</param>
    /// <exception cref="NotSupportedException">The provider has no activity view; see <see cref="Supports"/>.</exception>
    /// <exception cref="DbxException">The connection could not be opened, or the server failed while the sessions were read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public Task<ActivitySnapshot> LoadAsync(ConnectionSpec spec, CancellationToken token)
    {
        IActivityMonitor monitor = MonitorOf(spec);
        return RunAsync(spec, "could not read the sessions", connection => monitor.LoadAsync(connection, token), token);
    }

    /// <summary>Cancels the query a session is running. The session stays connected.</summary>
    /// <param name="spec">The connection the session is on.</param>
    /// <param name="sessionId">The session whose query to cancel.</param>
    /// <param name="token">Cancels the request.</param>
    /// <returns>Done, NotAllowed with the server's message, or Gone when the session no longer exists.</returns>
    /// <exception cref="NotSupportedException">The provider cannot cancel one query; see <see cref="CanCancelQuery"/>.</exception>
    /// <exception cref="DbxException">The connection could not be opened, or the server failed for a reason other than permission.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public async Task<StopOutcome> CancelQueryAsync(ConnectionSpec spec, int sessionId, CancellationToken token)
    {
        IActivityMonitor monitor = MonitorOf(spec);
        if (!monitor.CanCancelQuery)
        {
            throw new NotSupportedException($"{spec.ProviderInfo.DisplayName} cannot cancel one session's query; the session can only be killed.");
        }

        return await RunAsync(spec, "could not stop the session", connection => monitor.CancelQueryAsync(connection, sessionId, token), token)
            .ConfigureAwait(false);
    }

    /// <summary>Ends a session and its connection.</summary>
    /// <param name="spec">The connection the session is on.</param>
    /// <param name="sessionId">The session to end.</param>
    /// <param name="token">Cancels the request.</param>
    /// <returns>Done, NotAllowed with the server's message, or Gone when the session no longer exists.</returns>
    /// <exception cref="NotSupportedException">The provider has no activity view; see <see cref="Supports"/>.</exception>
    /// <exception cref="DbxException">The connection could not be opened, or the server failed for a reason other than permission.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public Task<StopOutcome> KillSessionAsync(ConnectionSpec spec, int sessionId, CancellationToken token)
    {
        IActivityMonitor monitor = MonitorOf(spec);
        return RunAsync(spec, "could not stop the session", connection => monitor.KillSessionAsync(connection, sessionId, token), token);
    }

    // Opens a connection, runs the action on it and closes it. A provider's pool can hand out a connection that the server has already
    // ended: the activity view lists the pooled connections of this process as idle sessions, so a kill can end one of them. The
    // provider then closes that connection and the next open gets another, so a failure on a closed connection is retried, at most
    // MaxAttempts times in all.
    private async Task<T> RunAsync<T>(ConnectionSpec spec, string detail, Func<DbConnection, Task<T>> action, CancellationToken token)
    {
        for (int attempt = 1; ; attempt++)
        {
            await using OpenedConnection opened = await opener.OpenAsync(spec, token).ConfigureAwait(false);
            try
            {
                return await action(opened.Connection).ConfigureAwait(false);
            }
            catch (DbException) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
            catch (DbException) when (attempt < MaxAttempts && opened.Connection.State != ConnectionState.Open)
            {
                // The connection was ended by the server; retry on a new one.
            }
            catch (DbException ex)
            {
                throw new DbxException(Message(spec, detail + ": " + ex.Message), ex);
            }
        }
    }

    private static IActivityMonitor MonitorOf(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return ActivityMonitors.For(spec.ProviderInfo)
            ?? throw new NotSupportedException($"{spec.ProviderInfo.DisplayName} has no activity view.");
    }

    private static string Message(ConnectionSpec spec, string detail) => $"connection '{spec.Name}': {detail}";
}
