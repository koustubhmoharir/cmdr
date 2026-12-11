using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Activity;

/// <summary>
/// The SQL Server activity monitor: the user sessions of <c>sys.dm_exec_sessions</c>, with their current requests and their last
/// statement. SQL Server cannot cancel another session's query, so the only action is <c>KILL</c>, which ends the session. The durations
/// are computed in SQL on the server's clock.
/// </summary>
/// <remarks>
/// Without <c>VIEW SERVER STATE</c> the login sees only its own sessions, and the visibility says so. The statement texts come from
/// <c>sys.dm_exec_sql_text</c> and the last statement of an idle session from <c>sys.dm_exec_connections</c>; both need
/// <c>VIEW SERVER STATE</c>, and SQL Server refuses them to a login without it even for its own sessions. So without the permission no
/// text is read, and each session's text is reported as hidden. A kill of a session that is gone is error 6106; a kill the login may not
/// make is an outcome, not an error.
/// </remarks>
internal sealed class SqlServerActivity : IActivityMonitor
{
    // Error 6106: the id is not an active process. The session has ended, so there is nothing to kill.
    internal const int ProcessNotActive = 6106;

    // Error 6101: the id is not a session id, as SQL Server's session ids are smallints. Nothing can be killed under it.
    internal const int SessionNotValid = 6101;

    // Error 6102: the login may not kill the session. Seen on the test server for a session the login cannot see.
    internal const int PermissionDenied = 6102;

    // The sessions, the current request of each, and the statement text. A running request gives its current statement, cut from the
    // request's byte offsets (the end -1 meaning the text's end); a session with no request gives its last statement.
    private const string SessionsHeadSql = """
        select cast(s.session_id as int) as session_id,
               db_name(coalesce(r.database_id, s.database_id)) as database_name,
               s.login_name,
               s.host_name,
               s.program_name,
               s.status as session_status,
               s.open_transaction_count,
               case when r.session_id is null then 0 else 1 end as has_request,
               r.status as request_status,
               r.wait_type,
               cast(r.blocking_session_id as int) as blocking_session_id,
               case when coalesce(r.sql_handle, c.most_recent_sql_handle) is null then 0 else 1 end as has_handle,
               todatetimeoffset(coalesce(r.start_time, s.last_request_start_time), datepart(tzoffset, sysdatetimeoffset())) as started,
               case when r.session_id is not null then datediff_big(millisecond, r.start_time, sysdatetime())
                    else datediff_big(millisecond, s.last_request_end_time, sysdatetime()) end as elapsed_ms,
               case when r.session_id is not null and r.statement_start_offset is not null then
                    substring(t.text, r.statement_start_offset / 2 + 1,
                        (case when r.statement_end_offset = -1 then datalength(t.text) else r.statement_end_offset end
                            - r.statement_start_offset) / 2 + 1)
                    else t.text end as query_text,
               todatetimeoffset(s.login_time, datepart(tzoffset, sysdatetimeoffset())) as login_time
        from sys.dm_exec_sessions as s
        left join sys.dm_exec_requests as r on r.session_id = s.session_id

        """;

    // With VIEW SERVER STATE: the handle of the session's most recent batch on its connection (sys.dm_exec_connections), and the text of
    // the handle (sys.dm_exec_sql_text).
    private const string TextWithViewSql = """
        outer apply (select top (1) x.most_recent_sql_handle from sys.dm_exec_connections as x where x.session_id = s.session_id) as c
        outer apply sys.dm_exec_sql_text(coalesce(r.sql_handle, c.most_recent_sql_handle)) as t

        """;

    // Without it SQL Server refuses both DMVs for the login, even for a null handle, so no text is read: the joins are replaced by nulls.
    private const string TextWithoutViewSql = """
        outer apply (select cast(null as varbinary(64)) as most_recent_sql_handle) as c
        outer apply (select cast(null as nvarchar(max)) as text) as t

        """;

    private const string SessionsTailSql = """
        where s.is_user_process = 1 and s.session_id <> @@SPID
        order by s.session_id
        """;

    internal const string SessionsSqlWithView = SessionsHeadSql + TextWithViewSql + SessionsTailSql;

    internal const string SessionsSqlWithoutView = SessionsHeadSql + TextWithoutViewSql + SessionsTailSql;

    private const string VisibilitySql = "select has_perms_by_name(null, null, 'VIEW SERVER STATE')";

    /// <inheritdoc/>
    public bool CanCancelQuery => false;

    /// <inheritdoc/>
    public async Task<ActivitySnapshot> LoadAsync(DbConnection connection, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ActivityVisibility visibility;
        await using (DbCommand command = ActivityCommands.Create(connection, VisibilitySql))
        {
            object? result = await command.ExecuteScalarAsync(token).ConfigureAwait(false);
            visibility = result is 1 ? ActivityVisibility.Full : ActivityVisibility.OwnSessionsOnly;
        }

        string sql = visibility == ActivityVisibility.Full ? SessionsSqlWithView : SessionsSqlWithoutView;
        var rows = new List<SqlServerRow>();
        await using (DbCommand command = ActivityCommands.Create(connection, sql))
        await using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                rows.Add(ReadRow(reader));
            }
        }

        return new ActivitySnapshot(rows.Select(row => Map(row, visibility)).ToList(), visibility);
    }

    /// <inheritdoc/>
    /// <exception cref="NotSupportedException">Always: SQL Server cannot cancel another session's query. Use <see cref="KillSessionAsync"/>.</exception>
    public Task<StopOutcome> CancelQueryAsync(DbConnection connection, int sessionId, CancellationToken token) =>
        throw new NotSupportedException("SQL Server cannot cancel another session's query; the session can only be killed.");

    /// <inheritdoc/>
    /// <remarks>
    /// <c>KILL</c> takes no parameters, so the id is written into the text. An <c>int</c> formatted in the invariant culture holds only
    /// digits and a sign, so it cannot change the statement.
    /// </remarks>
    public async Task<StopOutcome> KillSessionAsync(DbConnection connection, int sessionId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        string sql = "kill " + sessionId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await using DbCommand command = ActivityCommands.Create(connection, sql);
            await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return StopOutcome.Done();
        }
        catch (SqlException ex) when (ex.Number is ProcessNotActive or SessionNotValid)
        {
            return StopOutcome.Gone();
        }
        catch (SqlException ex) when (ex.Number == PermissionDenied)
        {
            return StopOutcome.NotAllowed(ex.Message);
        }
    }

    /// <summary>
    /// Maps one row of the sessions query to the session the view shows. A session with a request is running; one with an open
    /// transaction and no request is idle in transaction; any other is idle. Without VIEW SERVER STATE a statement that is not shown
    /// is hidden: the login has no right to see the others' text.
    /// </summary>
    /// <param name="row">The row as read.</param>
    /// <param name="visibility">What the login may see; decides whether a missing text of an idle session is hidden.</param>
    internal static SessionActivity Map(SqlServerRow row, ActivityVisibility visibility = ActivityVisibility.Full)
    {
        ActivityState state = row.HasRequest
            ? ActivityState.Running
            : row.OpenTransactions > 0 ? ActivityState.IdleInTransaction : ActivityState.Idle;
        bool hidden = row.QueryText is null && (row.HasHandle || visibility != ActivityVisibility.Full);
        return new SessionActivity(
            SessionId: row.SessionId,
            Database: row.Database,
            User: row.User,
            Host: row.Host,
            Program: row.Program,
            State: state,
            StateText: (row.HasRequest ? row.RequestStatus : row.SessionStatus) ?? string.Empty,
            Wait: row.HasRequest ? row.WaitType : null,
            BlockedBy: row.HasRequest && row.BlockingSessionId > 0 ? [row.BlockingSessionId] : [],
            Elapsed: row.ElapsedMilliseconds is { } ms ? TimeSpan.FromMilliseconds(Math.Max(0, ms)) : null,
            Started: row.Started,
            Connected: row.LoginTime,
            Query: hidden ? null : row.QueryText,
            QueryHidden: hidden);
    }

    private static SqlServerRow ReadRow(DbDataReader reader)
    {
        return new SqlServerRow(
            SessionId: reader.GetInt32(0),
            Database: NullableString(reader, 1),
            User: NullableString(reader, 2),
            Host: NullableString(reader, 3),
            Program: NullableString(reader, 4),
            SessionStatus: NullableString(reader, 5),
            OpenTransactions: reader.GetInt32(6),
            HasRequest: reader.GetInt32(7) == 1,
            RequestStatus: NullableString(reader, 8),
            WaitType: NullableString(reader, 9),
            BlockingSessionId: reader.IsDBNull(10) ? 0 : reader.GetInt32(10),
            HasHandle: reader.GetInt32(11) == 1,
            Started: reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12),
            ElapsedMilliseconds: reader.IsDBNull(13) ? null : reader.GetInt64(13),
            QueryText: NullableString(reader, 14),
            LoginTime: reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15));
    }

    private static string? NullableString(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>One row of the sessions query, as read. The elapsed time is in milliseconds, measured by the server.</summary>
    /// <param name="SessionId">The session id.</param>
    /// <param name="Database">The database the session is in.</param>
    /// <param name="User">The login name.</param>
    /// <param name="Host">The client host name.</param>
    /// <param name="Program">The program name.</param>
    /// <param name="SessionStatus">The session's status: running, sleeping, dormant and so on.</param>
    /// <param name="OpenTransactions">The number of open transactions of the session.</param>
    /// <param name="HasRequest">True when the session has a current request.</param>
    /// <param name="RequestStatus">The request's status; null without a request.</param>
    /// <param name="WaitType">The request's wait type; null when it is not waiting.</param>
    /// <param name="BlockingSessionId">The session that blocks the request; 0 when none.</param>
    /// <param name="HasHandle">True when the server has a statement handle for the session, whether or not the text is shown.</param>
    /// <param name="Started">When the current or last request started.</param>
    /// <param name="ElapsedMilliseconds">The server-measured elapsed time for the session's state; null when unknown.</param>
    /// <param name="QueryText">The statement's text; null when the server does not show it.</param>
    /// <param name="LoginTime">When the session logged in, in the server's offset; null when the server does not say.</param>
    internal sealed record SqlServerRow(
        int SessionId,
        string? Database,
        string? User,
        string? Host,
        string? Program,
        string? SessionStatus,
        int OpenTransactions,
        bool HasRequest,
        string? RequestStatus,
        string? WaitType,
        int BlockingSessionId,
        bool HasHandle,
        DateTimeOffset? Started,
        long? ElapsedMilliseconds,
        string? QueryText,
        DateTimeOffset? LoginTime);
}
