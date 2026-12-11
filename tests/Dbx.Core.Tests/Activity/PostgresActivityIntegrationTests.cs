using System.Data.Common;
using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;
using Npgsql;

namespace Dbx.Core.Tests.Activity;

/// <summary>
/// The PostgreSQL activity monitor on the dedicated <c>dbx_tests</c> database. Each test opens its own background connections with plain
/// ADO.NET, finds them by their backend pid, and closes them in <c>finally</c>. Visible skip when the database is not configured.
/// </summary>
public sealed class PostgresActivityIntegrationTests
{
    private static readonly CancellationToken NoCancel = CancellationToken.None;

    [PostgresFact]
    public async Task A_sleeping_query_is_listed_as_running_with_its_server_elapsed_time_and_text_and_can_be_cancelled()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
        await using var sleeper = new NpgsqlConnection(DedicatedPostgres());
        await sleeper.OpenAsync(NoCancel);
        int pid = sleeper.ProcessID;
        await using NpgsqlCommand sleep = new("select pg_sleep(30)", sleeper) { CommandTimeout = 0 };
        Task<object?> sleeping = sleep.ExecuteScalarAsync(NoCancel);

        try
        {
            (ActivitySnapshot _, SessionActivity? running) = await ActivityTestSupport.WaitForAsync(
                loader, spec, pid, session => session.State == ActivityState.Running && session.Query is not null);

            Assert.NotNull(running);
            Assert.Equal(ActivityState.Running, running.State);
            Assert.Equal("active", running.StateText);
            Assert.True(running.Elapsed > TimeSpan.Zero, "the elapsed time is measured on the server and is positive once the query runs");
            Assert.NotNull(running.Started);
            Assert.NotNull(running.Connected);
            Assert.True(running.Connected <= running.Started, "the session connected before its query started");
            Assert.Contains("pg_sleep", running.Query);
            Assert.False(running.QueryHidden);

            StopOutcome outcome = await loader.CancelQueryAsync(spec, pid, NoCancel);
            Assert.Equal(StopKind.Done, outcome.Kind);
            await Assert.ThrowsAnyAsync<DbException>(() => sleeping);

            // The session stays connected after its query is cancelled.
            (ActivitySnapshot _, SessionActivity? afterCancel) = await ActivityTestSupport.WaitForAsync(
                loader, spec, pid, session => session.State == ActivityState.Idle);
            Assert.NotNull(afterCancel);
            Assert.Equal(ActivityState.Idle, afterCancel.State);
        }
        finally
        {
            sleep.Cancel();
            await Settle(sleeping);
        }
    }

    [PostgresFact]
    public async Task An_idle_session_can_be_killed_and_is_gone_on_the_next_load()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
        await using var idle = new NpgsqlConnection(DedicatedPostgres());
        await idle.OpenAsync(NoCancel);
        int pid = idle.ProcessID;

        (ActivitySnapshot _, SessionActivity? listed) = await ActivityTestSupport.WaitForAsync(
            loader, spec, pid, session => session.State == ActivityState.Idle);
        Assert.NotNull(listed);

        StopOutcome killed = await loader.KillSessionAsync(spec, pid, NoCancel);

        Assert.Equal(StopKind.Done, killed.Kind);
        Assert.True(await ActivityTestSupport.WaitUntilGoneAsync(loader, spec, pid));
        StopOutcome again = await loader.KillSessionAsync(spec, pid, NoCancel);
        Assert.Equal(StopKind.Gone, again.Kind);
    }

    [PostgresFact]
    public async Task A_session_waiting_on_an_advisory_lock_is_listed_as_blocked_by_the_holder()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
        long key = Random.Shared.NextInt64(1, long.MaxValue);
        await using var holder = new NpgsqlConnection(DedicatedPostgres());
        await holder.OpenAsync(NoCancel);
        await using (NpgsqlCommand take = new("select pg_advisory_lock(@key)", holder))
        {
            take.Parameters.AddWithValue("key", key);
            await take.ExecuteScalarAsync(NoCancel);
        }

        await using var waiter = new NpgsqlConnection(DedicatedPostgres());
        await waiter.OpenAsync(NoCancel);
        int waiterPid = waiter.ProcessID;
        int holderPid = holder.ProcessID;
        await using NpgsqlCommand wait = new("select pg_advisory_lock(@key)", waiter) { CommandTimeout = 0 };
        wait.Parameters.AddWithValue("key", key);
        Task<object?> waiting = wait.ExecuteScalarAsync(NoCancel);

        try
        {
            (ActivitySnapshot _, SessionActivity? blocked) = await ActivityTestSupport.WaitForAsync(
                loader, spec, waiterPid, session => session.BlockedBy.Count > 0);

            Assert.NotNull(blocked);
            Assert.Equal([holderPid], blocked.BlockedBy);
            Assert.Equal("Lock: advisory", blocked.Wait);
            Assert.Equal(ActivityState.Running, blocked.State);
        }
        finally
        {
            wait.Cancel();
            await Settle(waiting);
            await using (NpgsqlCommand release = new("select pg_advisory_unlock_all()", holder))
            {
                await release.ExecuteScalarAsync(NoCancel);
            }
        }
    }

    [PostgresFact]
    public async Task The_visibility_is_reported_and_a_hidden_query_has_no_text()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
        await using var other = new NpgsqlConnection(DedicatedPostgres());
        await other.OpenAsync(NoCancel);
        int pid = other.ProcessID;

        (ActivitySnapshot snapshot, SessionActivity? listed) = await ActivityTestSupport.WaitForAsync(
            loader, spec, pid, session => session.State == ActivityState.Idle);

        // The rule, asked of the server directly: a superuser or a member of pg_read_all_stats sees every query.
        await using NpgsqlCommand rule = new(
            "select rolsuper or pg_has_role(current_user, 'pg_read_all_stats', 'member') from pg_roles where rolname = current_user",
            other);
        bool seesAll = await rule.ExecuteScalarAsync(NoCancel) is true;
        Assert.Equal(seesAll ? ActivityVisibility.Full : ActivityVisibility.OthersQueriesHidden, snapshot.Visibility);
        Assert.NotNull(listed);
        Assert.All(snapshot.Sessions.Where(session => session.QueryHidden), session => Assert.Null(session.Query));
    }

    // A connection that this test alone holds: not pooled. A pooled connection that a test kills would be ended on the server and then
    // handed to the next test that opens the same connection string, which fails on its first command.
    private static string DedicatedPostgres() =>
        new NpgsqlConnectionStringBuilder(TestDatabases.PostgresConnectionString()) { Pooling = false }.ConnectionString;

    // Waits for a background command to end after its connection was cancelled; the cancel's own error is expected and ignored.
    private static async Task Settle<T>(Task<T> background)
    {
        try
        {
            await background.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or OperationCanceledException)
        {
        }
    }
}
