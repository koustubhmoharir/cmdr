using Dbx.Core.Activity;

namespace Dbx.Core.Tests.Activity;

/// <summary>The mapping of a SQL Server row to a session, without a server.</summary>
public sealed class SqlServerActivityMappingTests
{
    [Fact]
    public void A_session_with_a_request_is_running_with_the_request_status_wait_and_elapsed_time()
    {
        var started = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.FromHours(1));
        SessionActivity session = SqlServerActivity.Map(Row(
            hasRequest: true,
            requestStatus: "suspended",
            waitType: "WAITFOR",
            elapsedMilliseconds: 4_000,
            started: started,
            queryText: "waitfor delay '00:00:30'"));

        Assert.Equal(ActivityState.Running, session.State);
        Assert.Equal("suspended", session.StateText);
        Assert.Equal("WAITFOR", session.Wait);
        Assert.Equal(TimeSpan.FromSeconds(4), session.Elapsed);
        Assert.Equal(started, session.Started);
        Assert.Equal("waitfor delay '00:00:30'", session.Query);
        Assert.False(session.QueryHidden);
    }

    [Fact]
    public void A_session_with_no_request_and_an_open_transaction_is_idle_in_transaction()
    {
        SessionActivity session = SqlServerActivity.Map(Row(
            hasRequest: false,
            sessionStatus: "sleeping",
            openTransactions: 1,
            elapsedMilliseconds: 90_000,
            queryText: "update t set x = 1"));

        Assert.Equal(ActivityState.IdleInTransaction, session.State);
        Assert.Equal("sleeping", session.StateText);
        Assert.Equal(TimeSpan.FromSeconds(90), session.Elapsed);
        Assert.Equal("update t set x = 1", session.Query);
    }

    [Fact]
    public void A_session_with_no_request_and_no_transaction_is_idle_and_has_no_wait_or_block()
    {
        SessionActivity session = SqlServerActivity.Map(Row(
            hasRequest: false,
            sessionStatus: "sleeping",
            waitType: "ASYNC_NETWORK_IO",
            blockingSessionId: 12,
            elapsedMilliseconds: 500));

        Assert.Equal(ActivityState.Idle, session.State);
        Assert.Null(session.Wait);
        Assert.Empty(session.BlockedBy);
    }

    [Fact]
    public void A_blocked_request_lists_the_blocking_session()
    {
        SessionActivity session = SqlServerActivity.Map(Row(hasRequest: true, requestStatus: "suspended", waitType: "LCK_M_X", blockingSessionId: 57));

        Assert.Equal([57], session.BlockedBy);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void A_blocking_value_that_is_not_a_session_id_means_not_blocked(int blocking)
    {
        SessionActivity session = SqlServerActivity.Map(Row(hasRequest: true, requestStatus: "running", blockingSessionId: blocking));

        Assert.Empty(session.BlockedBy);
    }

    [Fact]
    public void A_statement_the_server_hides_gives_no_query_and_says_it_is_hidden()
    {
        SessionActivity session = SqlServerActivity.Map(Row(hasRequest: true, requestStatus: "running", hasHandle: true, queryText: null));

        Assert.Null(session.Query);
        Assert.True(session.QueryHidden);
    }

    [Fact]
    public void A_session_with_no_statement_at_all_is_not_hidden()
    {
        SessionActivity session = SqlServerActivity.Map(Row(hasRequest: false, sessionStatus: "sleeping", hasHandle: false, queryText: null));

        Assert.Null(session.Query);
        Assert.False(session.QueryHidden);
    }

    [Fact]
    public void A_null_elapsed_time_is_null_and_a_negative_one_is_zero()
    {
        Assert.Null(SqlServerActivity.Map(Row(hasRequest: false, sessionStatus: "sleeping", elapsedMilliseconds: null)).Elapsed);
        Assert.Equal(TimeSpan.Zero, SqlServerActivity.Map(Row(hasRequest: false, sessionStatus: "sleeping", elapsedMilliseconds: -1)).Elapsed);
    }

    [Fact]
    public void The_login_time_is_the_connected_time_and_null_when_the_server_does_not_say()
    {
        var connected = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal(connected, SqlServerActivity.Map(Row(hasRequest: false, connected: connected)).Connected);
        Assert.Null(SqlServerActivity.Map(Row(hasRequest: false, connected: null)).Connected);
    }

    [Fact]
    public void An_idle_statement_the_login_cannot_read_is_hidden_without_view_server_state_and_not_with_it()
    {
        SqlServerActivity.SqlServerRow idle = Row(hasRequest: false, sessionStatus: "sleeping", hasHandle: false, queryText: null);

        SessionActivity own = SqlServerActivity.Map(idle, ActivityVisibility.OwnSessionsOnly);
        SessionActivity full = SqlServerActivity.Map(idle, ActivityVisibility.Full);

        Assert.Null(own.Query);
        Assert.True(own.QueryHidden);
        Assert.False(full.QueryHidden);
    }

    private static SqlServerActivity.SqlServerRow Row(
        bool hasRequest,
        string? requestStatus = null,
        string? sessionStatus = "sleeping",
        int openTransactions = 0,
        string? waitType = null,
        int blockingSessionId = 0,
        bool hasHandle = true,
        DateTimeOffset? started = null,
        long? elapsedMilliseconds = 1_000,
        string? queryText = "select 1",
        DateTimeOffset? connected = null) =>
        new(
            SessionId: 57,
            Database: "dbx_tests",
            User: "dbx_test",
            Host: "client",
            Program: "sqlcmd",
            SessionStatus: sessionStatus,
            OpenTransactions: openTransactions,
            HasRequest: hasRequest,
            RequestStatus: requestStatus,
            WaitType: waitType,
            BlockingSessionId: blockingSessionId,
            HasHandle: hasHandle,
            Started: started,
            ElapsedMilliseconds: elapsedMilliseconds,
            QueryText: queryText,
            LoginTime: connected);
}
