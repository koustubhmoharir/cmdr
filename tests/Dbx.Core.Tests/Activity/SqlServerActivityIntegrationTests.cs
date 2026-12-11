using System.Data.Common;
using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Tests.Activity;

/// <summary>
/// The SQL Server activity monitor on the dedicated <c>dbx_tests</c> database. What a test may assert depends on what the test login
/// can see: with <c>VIEW SERVER STATE</c> the monitor lists every session and kills work; without it the monitor lists only the login's
/// own sessions, and a kill of another session is refused. Each test checks the branch the load reports. Background connections are
/// opened with plain ADO.NET and closed in <c>finally</c>. Visible skip when the database is not configured.
/// </summary>
public sealed class SqlServerActivityIntegrationTests
{
    private static readonly CancellationToken NoCancel = CancellationToken.None;

    [SqlServerFact]
    public async Task A_waiting_statement_is_listed_as_running_and_a_kill_is_done_or_refused_by_visibility()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
        await using var sleeper = new SqlConnection(DedicatedSqlServer());
        await sleeper.OpenAsync(NoCancel);
        int spid = sleeper.ServerProcessId;
        await using var wait = new SqlCommand("waitfor delay '00:00:30'", sleeper) { CommandTimeout = 0 };
        Task<int> waiting = wait.ExecuteNonQueryAsync(NoCancel);

        try
        {
            (ActivitySnapshot snapshot, SessionActivity? found) = await ActivityTestSupport.WaitForAsync(
                loader, spec, spid, session => session.State == ActivityState.Running);

            if (snapshot.Visibility == ActivityVisibility.Full)
            {
                Assert.NotNull(found);
                Assert.Equal(ActivityState.Running, found.State);
                Assert.True(found.Elapsed > TimeSpan.Zero, "the elapsed time is measured on the server and is positive once the request runs");
                Assert.Contains("waitfor", found.Query);
                Assert.False(found.QueryHidden);
                Assert.NotNull(found.Connected);
                Assert.True(found.Connected <= found.Started, "the session logged in before its request started");

                StopOutcome outcome = await loader.KillSessionAsync(spec, spid, NoCancel);
                Assert.True(outcome.Kind is StopKind.Done or StopKind.NotAllowed, $"unexpected kill outcome {outcome.Kind}");
            }
            else
            {
                Assert.Equal(ActivityVisibility.OwnSessionsOnly, snapshot.Visibility);
                Assert.Null(found);
                StopOutcome outcome = await loader.KillSessionAsync(spec, spid, NoCancel);
                Assert.Equal(StopKind.NotAllowed, outcome.Kind);
                Assert.False(string.IsNullOrWhiteSpace(outcome.Message));
            }
        }
        finally
        {
            wait.Cancel();
            await Settle(waiting);
        }
    }

    [SqlServerFact]
    public async Task An_idle_session_is_listed_with_its_last_statement_and_a_kill_is_done_or_refused_by_visibility()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
        await using var idle = new SqlConnection(DedicatedSqlServer());
        await idle.OpenAsync(NoCancel);
        int spid = idle.ServerProcessId;
        await using (var select = new SqlCommand("select 1 as idle_marker", idle))
        {
            await select.ExecuteNonQueryAsync(NoCancel);
        }

        (ActivitySnapshot snapshot, SessionActivity? found) = await ActivityTestSupport.WaitForAsync(
            loader, spec, spid, session => session.State == ActivityState.Idle);

        if (snapshot.Visibility == ActivityVisibility.Full)
        {
            Assert.NotNull(found);
            Assert.Equal(ActivityState.Idle, found.State);
            Assert.Contains("idle_marker", found.Query);
            Assert.NotNull(found.Elapsed);

            StopOutcome outcome = await loader.KillSessionAsync(spec, spid, NoCancel);
            Assert.True(outcome.Kind is StopKind.Done or StopKind.NotAllowed, $"unexpected kill outcome {outcome.Kind}");
            if (outcome.Kind == StopKind.Done)
            {
                Assert.True(await ActivityTestSupport.WaitUntilGoneAsync(loader, spec, spid));
                Assert.Equal(StopKind.Gone, (await loader.KillSessionAsync(spec, spid, NoCancel)).Kind);
            }
        }
        else
        {
            Assert.Null(found);
            Assert.Equal(StopKind.NotAllowed, (await loader.KillSessionAsync(spec, spid, NoCancel)).Kind);
        }
    }

    [SqlServerFact]
    public async Task A_session_with_an_open_transaction_and_no_request_is_idle_in_transaction()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
        await using var holder = new SqlConnection(DedicatedSqlServer());
        await holder.OpenAsync(NoCancel);
        int spid = holder.ServerProcessId;
        await using (var begin = new SqlCommand("begin transaction; select 1 as in_transaction", holder))
        {
            await begin.ExecuteNonQueryAsync(NoCancel);
        }

        try
        {
            (ActivitySnapshot snapshot, SessionActivity? found) = await ActivityTestSupport.WaitForAsync(
                loader, spec, spid, session => session.State == ActivityState.IdleInTransaction);

            if (snapshot.Visibility == ActivityVisibility.Full)
            {
                Assert.NotNull(found);
                Assert.Equal(ActivityState.IdleInTransaction, found.State);
                Assert.NotNull(found.Elapsed);
                Assert.Contains("in_transaction", found.Query);
            }
            else
            {
                Assert.Null(found);
            }
        }
        finally
        {
            await using (var rollback = new SqlCommand("rollback", holder))
            {
                await rollback.ExecuteNonQueryAsync(NoCancel);
            }
        }
    }

    [SqlServerFact]
    public async Task A_request_blocked_by_an_update_lock_is_listed_with_the_blocking_session()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
        string table = "dbx_activity_" + Guid.NewGuid().ToString("N");
        await ExecuteAsync($"create table dbo.{table} (id int not null primary key, x int not null); insert into dbo.{table} values (1, 0)");
        try
        {
            await using var holder = new SqlConnection(DedicatedSqlServer());
            await holder.OpenAsync(NoCancel);
            int holderSpid = holder.ServerProcessId;
            await using (var hold = new SqlCommand($"begin transaction; update dbo.{table} set x = 1 where id = 1", holder))
            {
                await hold.ExecuteNonQueryAsync(NoCancel);
            }

            await using var waiter = new SqlConnection(DedicatedSqlServer());
            await waiter.OpenAsync(NoCancel);
            int waiterSpid = waiter.ServerProcessId;
            await using var blocked = new SqlCommand($"update dbo.{table} set x = 2 where id = 1", waiter) { CommandTimeout = 0 };
            Task<int> blockedUpdate = blocked.ExecuteNonQueryAsync(NoCancel);

            try
            {
                (ActivitySnapshot snapshot, SessionActivity? found) = await ActivityTestSupport.WaitForAsync(
                    loader, spec, waiterSpid, session => session.BlockedBy.Count > 0);

                if (snapshot.Visibility == ActivityVisibility.Full)
                {
                    Assert.NotNull(found);
                    Assert.Equal([holderSpid], found.BlockedBy);
                    Assert.False(string.IsNullOrEmpty(found.Wait));
                    Assert.Equal(ActivityState.Running, found.State);
                }
                else
                {
                    Assert.Null(found);
                }
            }
            finally
            {
                blocked.Cancel();
                await Settle(blockedUpdate);
                await using (var rollback = new SqlCommand("rollback", holder))
                {
                    await rollback.ExecuteNonQueryAsync(NoCancel);
                }
            }
        }
        finally
        {
            await ExecuteAsync($"drop table dbo.{table}");
        }
    }

    [SqlServerFact]
    public async Task The_visibility_is_full_or_own_sessions_only_and_a_session_that_is_gone_is_gone()
    {
        ActivityLoader loader = ActivityTestSupport.Loader();
        ConnectionSpec spec = ActivityTestSupport.Spec(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());

        ActivitySnapshot snapshot = await loader.LoadAsync(spec, NoCancel);

        // The rule, asked of the server directly: VIEW SERVER STATE, granted or not.
        object? granted;
        await using (var connection = new SqlConnection(DedicatedSqlServer()))
        {
            await connection.OpenAsync(NoCancel);
            await using var check = new SqlCommand("select has_perms_by_name(null, null, 'VIEW SERVER STATE')", connection);
            granted = await check.ExecuteScalarAsync(NoCancel);
        }

        Assert.Equal(granted is 1 ? ActivityVisibility.Full : ActivityVisibility.OwnSessionsOnly, snapshot.Visibility);
        Assert.All(snapshot.Sessions, session => Assert.NotEqual(0, session.SessionId));
        Assert.Equal(StopKind.Gone, (await loader.KillSessionAsync(spec, int.MaxValue, NoCancel)).Kind);
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(DedicatedSqlServer());
        await connection.OpenAsync(NoCancel);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(NoCancel);
    }

    // A connection that this test alone holds: not pooled, so a session the test ends is never handed to another test.
    private static string DedicatedSqlServer() =>
        new SqlConnectionStringBuilder(TestDatabases.SqlServerConnectionString()) { Pooling = false }.ConnectionString;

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
