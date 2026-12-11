using System.Data.Common;
using Npgsql;

namespace Dbx.Core.Activity;

/// <summary>
/// The PostgreSQL activity monitor: the client backends of <c>pg_stat_activity</c>, cancelled with <c>pg_cancel_backend</c> and ended with
/// <c>pg_terminate_backend</c>. The durations are computed in SQL on the server's clock.
/// </summary>
/// <remarks>
/// A login that is not a superuser and not a member of <c>pg_read_all_stats</c> sees the query text of the other sessions as
/// <c>&lt;insufficient privilege&gt;</c>; the monitor reports that as a hidden query. A permission refusal of a cancel or a kill is
/// SQLSTATE 42501 and is an outcome, not an error.
/// </remarks>
internal sealed class PostgresActivity : IActivityMonitor
{
    // The server's word for a query text it will not show the login.
    internal const string HiddenQueryText = "<insufficient privilege>";

    // SQLSTATE 42501: insufficient_privilege, which the cancel and terminate functions raise when the login may not signal the backend.
    internal const string PermissionDeniedState = "42501";

    // The elapsed time is measured from the start of the state the session is in: the running query, the open transaction, or the last
    // state change of an idle session (the end of its last query). clock_timestamp() reads the server's clock at the statement's run.
    internal const string SessionsSql = """
        select a.pid,
               a.datname,
               a.usename,
               coalesce(a.client_hostname, a.client_addr::text) as client_host,
               nullif(a.application_name, '') as application,
               a.state,
               a.wait_event_type,
               a.wait_event,
               pg_blocking_pids(a.pid) as blocked_by,
               a.query_start,
               a.query,
               (extract(epoch from clock_timestamp() - case
                    when a.state = 'active' then a.query_start
                    when a.state like 'idle in transaction%' then a.xact_start
                    else a.state_change end) * 1000)::bigint as elapsed_ms,
               a.backend_start
        from pg_stat_activity as a
        where a.backend_type = 'client backend' and a.pid <> pg_backend_pid()
        order by a.pid
        """;

    private const string VisibilitySql =
        "select rolsuper or pg_has_role(current_user, 'pg_read_all_stats', 'member') from pg_roles where rolname = current_user";

    private const string CancelSql = "select pg_cancel_backend(@pid)";

    private const string KillSql = "select pg_terminate_backend(@pid)";

    private const string ExistsSql = "select exists (select 1 from pg_stat_activity where pid = @pid)";

    /// <inheritdoc/>
    public bool CanCancelQuery => true;

    /// <inheritdoc/>
    public async Task<ActivitySnapshot> LoadAsync(DbConnection connection, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ActivityVisibility visibility = await ReadVisibilityAsync(connection, token).ConfigureAwait(false);

        var rows = new List<PostgresRow>();
        await using (DbCommand command = ActivityCommands.Create(connection, SessionsSql))
        await using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                rows.Add(ReadRow(reader));
            }
        }

        return new ActivitySnapshot(rows.Select(Map).ToList(), visibility);
    }

    /// <inheritdoc/>
    public Task<StopOutcome> CancelQueryAsync(DbConnection connection, int sessionId, CancellationToken token) =>
        SignalAsync(connection, CancelSql, sessionId, token);

    /// <inheritdoc/>
    public Task<StopOutcome> KillSessionAsync(DbConnection connection, int sessionId, CancellationToken token) =>
        SignalAsync(connection, KillSql, sessionId, token);

    /// <summary>The state of a session, from <c>pg_stat_activity.state</c>: active, the two idle-in-transaction states, idle, or other.</summary>
    /// <param name="state">The provider's state word; null when the server gives none.</param>
    internal static ActivityState StateOf(string? state) => state switch
    {
        "active" => ActivityState.Running,
        "idle in transaction" or "idle in transaction (aborted)" => ActivityState.IdleInTransaction,
        "idle" => ActivityState.Idle,
        _ => ActivityState.Other,
    };

    /// <summary>What a session waits on, as <c>type: event</c>; null when the session is not waiting.</summary>
    /// <param name="eventType">The wait event type, such as <c>Lock</c>.</param>
    /// <param name="eventName">The wait event, such as <c>transactionid</c>.</param>
    internal static string? WaitOf(string? eventType, string? eventName)
    {
        if (eventType is null)
        {
            return null;
        }

        return eventName is null ? eventType : eventType + ": " + eventName;
    }

    /// <summary>Maps one row of the sessions query to the session the view shows.</summary>
    /// <param name="row">The row as read.</param>
    internal static SessionActivity Map(PostgresRow row)
    {
        bool hidden = row.Query == HiddenQueryText;
        return new SessionActivity(
            SessionId: row.Pid,
            Database: row.Database,
            User: row.User,
            Host: row.Host,
            Program: row.Program,
            State: StateOf(row.State),
            StateText: row.State ?? string.Empty,
            Wait: WaitOf(row.WaitEventType, row.WaitEvent),
            BlockedBy: row.BlockedBy,
            Elapsed: row.ElapsedMilliseconds is { } ms ? TimeSpan.FromMilliseconds(Math.Max(0, ms)) : null,
            Started: row.QueryStart,
            Connected: row.BackendStart,
            Query: hidden ? null : row.Query,
            QueryHidden: hidden);
    }

    private static PostgresRow ReadRow(DbDataReader reader)
    {
        return new PostgresRow(
            Pid: reader.GetInt32(0),
            Database: NullableString(reader, 1),
            User: NullableString(reader, 2),
            Host: NullableString(reader, 3),
            Program: NullableString(reader, 4),
            State: NullableString(reader, 5),
            WaitEventType: NullableString(reader, 6),
            WaitEvent: NullableString(reader, 7),
            BlockedBy: reader.IsDBNull(8) ? [] : reader.GetFieldValue<int[]>(8),
            QueryStart: reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
            Query: NullableString(reader, 10),
            ElapsedMilliseconds: reader.IsDBNull(11) ? null : reader.GetInt64(11),
            BackendStart: reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12));
    }

    private static string? NullableString(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static async Task<ActivityVisibility> ReadVisibilityAsync(DbConnection connection, CancellationToken token)
    {
        await using DbCommand command = ActivityCommands.Create(connection, VisibilitySql);
        object? result = await command.ExecuteScalarAsync(token).ConfigureAwait(false);
        return result is true ? ActivityVisibility.Full : ActivityVisibility.OthersQueriesHidden;
    }

    // A refusal is an outcome. A session that is no longer there is Gone; a false result for a session still there is a refusal too.
    private static async Task<StopOutcome> SignalAsync(DbConnection connection, string sql, int sessionId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            await using DbCommand command = ActivityCommands.Create(connection, sql, ("pid", sessionId));
            object? result = await command.ExecuteScalarAsync(token).ConfigureAwait(false);
            if (result is true)
            {
                return StopOutcome.Done();
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PermissionDeniedState)
        {
            return StopOutcome.NotAllowed(ex.MessageText);
        }

        return await ExistsAsync(connection, sessionId, token).ConfigureAwait(false)
            ? StopOutcome.NotAllowed($"PostgreSQL did not end the process {sessionId}; the login may not signal it.")
            : StopOutcome.Gone();
    }

    private static async Task<bool> ExistsAsync(DbConnection connection, int sessionId, CancellationToken token)
    {
        await using DbCommand command = ActivityCommands.Create(connection, ExistsSql, ("pid", sessionId));
        return await command.ExecuteScalarAsync(token).ConfigureAwait(false) is true;
    }

    /// <summary>One row of the sessions query, as read. The elapsed time is in milliseconds, measured by the server.</summary>
    /// <param name="Pid">The backend process id.</param>
    /// <param name="Database">The database name.</param>
    /// <param name="User">The login name.</param>
    /// <param name="Host">The client host name, or its address.</param>
    /// <param name="Program">The application name; null when empty.</param>
    /// <param name="State">The provider's state word.</param>
    /// <param name="WaitEventType">The wait event type; null when not waiting.</param>
    /// <param name="WaitEvent">The wait event.</param>
    /// <param name="BlockedBy">The pids that block the session.</param>
    /// <param name="QueryStart">When the current or last query started.</param>
    /// <param name="Query">The query text, possibly the hidden-text marker.</param>
    /// <param name="ElapsedMilliseconds">The server-measured elapsed time for the session's state; null when unknown.</param>
    /// <param name="BackendStart">When the backend process started, which is when the session connected; null when unknown.</param>
    internal sealed record PostgresRow(
        int Pid,
        string? Database,
        string? User,
        string? Host,
        string? Program,
        string? State,
        string? WaitEventType,
        string? WaitEvent,
        IReadOnlyList<int> BlockedBy,
        DateTimeOffset? QueryStart,
        string? Query,
        long? ElapsedMilliseconds,
        DateTimeOffset? BackendStart);
}
