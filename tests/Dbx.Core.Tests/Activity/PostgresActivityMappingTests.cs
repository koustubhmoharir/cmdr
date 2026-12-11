using Dbx.Core.Activity;

namespace Dbx.Core.Tests.Activity;

/// <summary>The mapping of a PostgreSQL row to a session, without a server.</summary>
public sealed class PostgresActivityMappingTests
{
    [Theory]
    [InlineData("active", ActivityState.Running)]
    [InlineData("idle in transaction", ActivityState.IdleInTransaction)]
    [InlineData("idle in transaction (aborted)", ActivityState.IdleInTransaction)]
    [InlineData("idle", ActivityState.Idle)]
    [InlineData("fastpath function call", ActivityState.Other)]
    [InlineData("disabled", ActivityState.Other)]
    [InlineData(null, ActivityState.Other)]
    public void The_state_word_maps_to_the_state(string? word, ActivityState expected)
    {
        Assert.Equal(expected, PostgresActivity.StateOf(word));
    }

    [Fact]
    public void A_wait_is_the_type_and_the_event_and_null_when_not_waiting()
    {
        Assert.Equal("Lock: transactionid", PostgresActivity.WaitOf("Lock", "transactionid"));
        Assert.Equal("Client", PostgresActivity.WaitOf("Client", null));
        Assert.Null(PostgresActivity.WaitOf(null, null));
        Assert.Null(PostgresActivity.WaitOf(null, "ignored"));
    }

    [Fact]
    public void An_active_session_maps_to_a_running_session_with_its_query_and_server_elapsed_time()
    {
        var started = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var row = Row(state: "active", query: "select pg_sleep(30)", elapsedMilliseconds: 12_500, queryStart: started);

        SessionActivity session = PostgresActivity.Map(row);

        Assert.Equal(42, session.SessionId);
        Assert.Equal(ActivityState.Running, session.State);
        Assert.Equal("active", session.StateText);
        Assert.Equal(TimeSpan.FromMilliseconds(12_500), session.Elapsed);
        Assert.Equal(started, session.Started);
        Assert.Equal("select pg_sleep(30)", session.Query);
        Assert.False(session.QueryHidden);
    }

    [Fact]
    public void The_backend_start_is_the_connected_time_and_null_when_the_server_does_not_say()
    {
        var connected = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal(connected, PostgresActivity.Map(Row(state: "idle", backendStart: connected)).Connected);
        Assert.Null(PostgresActivity.Map(Row(state: "idle", backendStart: null)).Connected);
    }

    [Fact]
    public void The_hidden_query_marker_gives_no_query_and_says_it_is_hidden()
    {
        SessionActivity session = PostgresActivity.Map(Row(state: "active", query: PostgresActivity.HiddenQueryText));

        Assert.Null(session.Query);
        Assert.True(session.QueryHidden);
    }

    [Fact]
    public void A_query_that_only_looks_like_the_marker_is_shown()
    {
        SessionActivity session = PostgresActivity.Map(Row(state: "active", query: "<insufficient privilege> x"));

        Assert.Equal("<insufficient privilege> x", session.Query);
        Assert.False(session.QueryHidden);
    }

    [Fact]
    public void A_session_that_is_blocked_lists_the_blocking_pids_and_its_wait()
    {
        SessionActivity session = PostgresActivity.Map(Row(
            state: "active",
            waitEventType: "Lock",
            waitEvent: "advisory",
            blockedBy: [7, 9]));

        Assert.Equal("Lock: advisory", session.Wait);
        Assert.Equal([7, 9], session.BlockedBy);
    }

    [Fact]
    public void An_idle_in_transaction_session_is_idle_in_transaction_and_keeps_its_last_query()
    {
        SessionActivity session = PostgresActivity.Map(Row(state: "idle in transaction (aborted)", query: "update t set x = 1", elapsedMilliseconds: 61_000));

        Assert.Equal(ActivityState.IdleInTransaction, session.State);
        Assert.Equal("idle in transaction (aborted)", session.StateText);
        Assert.Equal(TimeSpan.FromSeconds(61), session.Elapsed);
        Assert.Equal("update t set x = 1", session.Query);
    }

    [Fact]
    public void A_negative_elapsed_time_from_clock_skew_is_shown_as_zero_and_a_missing_one_as_null()
    {
        Assert.Equal(TimeSpan.Zero, PostgresActivity.Map(Row(state: "idle", elapsedMilliseconds: -3)).Elapsed);
        Assert.Null(PostgresActivity.Map(Row(state: "idle", elapsedMilliseconds: null)).Elapsed);
    }

    [Fact]
    public void The_host_program_user_and_database_pass_through_and_an_empty_program_is_null()
    {
        SessionActivity session = PostgresActivity.Map(Row(
            state: "idle",
            database: "sales",
            user: "reporter",
            host: "10.0.0.5",
            program: null));

        Assert.Equal("sales", session.Database);
        Assert.Equal("reporter", session.User);
        Assert.Equal("10.0.0.5", session.Host);
        Assert.Null(session.Program);
    }

    private static PostgresActivity.PostgresRow Row(
        string? state,
        string? query = null,
        long? elapsedMilliseconds = null,
        DateTimeOffset? queryStart = null,
        string? waitEventType = null,
        string? waitEvent = null,
        int[]? blockedBy = null,
        string? database = "dbx_tests",
        string? user = "dbx_test",
        string? host = null,
        string? program = "psql",
        DateTimeOffset? backendStart = null) =>
        new(
            Pid: 42,
            Database: database,
            User: user,
            Host: host,
            Program: program,
            State: state,
            WaitEventType: waitEventType,
            WaitEvent: waitEvent,
            BlockedBy: blockedBy ?? [],
            QueryStart: queryStart,
            Query: query,
            ElapsedMilliseconds: elapsedMilliseconds,
            BackendStart: backendStart);
}
