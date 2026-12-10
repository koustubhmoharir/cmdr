using System.Data;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Execution;

/// <summary>
/// Runs query sessions against the dedicated <c>dbx_tests</c> databases, PostgreSQL and SQL Server. Each scenario is written once
/// and run for both providers; the SQL that differs is passed in. The tests are visible skips when the databases are not configured.
/// </summary>
public sealed class QuerySessionIntegrationTests
{
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(60);

    /// <summary>One provider's test database and the SQL that differs between providers.</summary>
    private sealed record Target(ProviderInfo Provider, bool IsPostgres)
    {
        public static readonly Target PostgreSql = new(KnownProviders.PostgreSql, IsPostgres: true);
        public static readonly Target SqlServer = new(KnownProviders.SqlServer, IsPostgres: false);

        public string ConnectionString => IsPostgres ? TestDatabases.PostgresConnectionString() : TestDatabases.SqlServerConnectionString();

        public string Pick(string sqlServer, string postgres) => IsPostgres ? postgres : sqlServer;

        public ConnectionSpec Spec(params KeyValuePair<string, string>[] variables) =>
            new("dbx_tests", Provider.InvariantName, Provider, ConnectionString, variables, []);
    }

    // ---- Types and result sets ----

    [PostgresFact]
    public async Task Column_types_and_values_on_PostgreSQL()
    {
        await AssertColumnTypesAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Column_types_and_values_on_SQL_Server()
    {
        await AssertColumnTypesAsync(Target.SqlServer);
    }

    [PostgresFact]
    public async Task Two_result_sets_in_one_batch_on_PostgreSQL()
    {
        await AssertTwoResultSetsAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Two_result_sets_in_one_batch_on_SQL_Server()
    {
        await AssertTwoResultSetsAsync(Target.SqlServer);
    }

    [PostgresFact]
    public async Task Row_cap_delivers_five_of_twelve_rows_on_PostgreSQL()
    {
        await AssertRowCapAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Row_cap_delivers_five_of_twelve_rows_on_SQL_Server()
    {
        await AssertRowCapAsync(Target.SqlServer);
    }

    [PostgresFact]
    public async Task Rows_are_delivered_in_batches_of_200_on_PostgreSQL()
    {
        await AssertBatchesAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Rows_are_delivered_in_batches_of_200_on_SQL_Server()
    {
        await AssertBatchesAsync(Target.SqlServer);
    }

    // ---- Messages and errors ----

    [PostgresFact]
    public async Task Raise_notice_arrives_as_an_info_message_on_PostgreSQL()
    {
        await AssertServerMessageAsync(Target.PostgreSql, "do $$ begin raise notice 'hello from notice'; end $$", "hello from notice");
    }

    [SqlServerFact]
    public async Task Print_arrives_as_an_info_message_on_SQL_Server()
    {
        await AssertServerMessageAsync(Target.SqlServer, "print 'hello from print'\nselect 1 as x", "hello from print");
    }

    [PostgresFact]
    public async Task Error_on_line_three_maps_to_editor_line_twelve_on_PostgreSQL()
    {
        await AssertErrorLineAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Error_on_line_three_maps_to_editor_line_twelve_on_SQL_Server()
    {
        await AssertErrorLineAsync(Target.SqlServer);
    }

    [PostgresFact]
    public async Task Rows_affected_for_an_insert_and_no_message_for_a_query_on_PostgreSQL()
    {
        await AssertRowsAffectedAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Rows_affected_for_an_insert_and_no_message_for_a_query_on_SQL_Server()
    {
        await AssertRowsAffectedAsync(Target.SqlServer);
    }

    // ---- Session state, reconnects and cancellation ----

    [PostgresFact]
    public async Task Temp_table_persists_across_runs_on_PostgreSQL()
    {
        await AssertTempTableAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Temp_table_persists_across_runs_on_SQL_Server()
    {
        await AssertTempTableAsync(Target.SqlServer);
    }

    [PostgresFact]
    public async Task Cancelling_a_sleep_finishes_as_cancelled_and_the_session_still_works_on_PostgreSQL()
    {
        await AssertCancelAsync(Target.PostgreSql, "select pg_sleep(30)");
    }

    [SqlServerFact]
    public async Task Cancelling_a_wait_finishes_as_cancelled_and_the_session_still_works_on_SQL_Server()
    {
        await AssertCancelAsync(Target.SqlServer, "waitfor delay '00:00:30'");
    }

    [PostgresFact]
    public async Task Server_session_id_is_the_backend_pid_once_open_and_null_after_dispose_on_PostgreSQL()
    {
        await AssertServerSessionIdAsync(Target.PostgreSql, "select pg_backend_pid() as id");
    }

    [SqlServerFact]
    public async Task Server_session_id_is_the_spid_once_open_and_null_after_dispose_on_SQL_Server()
    {
        await AssertServerSessionIdAsync(Target.SqlServer, "select @@SPID as id");
    }

    [PostgresFact]
    public async Task Broken_connection_is_reopened_on_the_next_run_on_PostgreSQL()
    {
        await AssertReopenAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Broken_connection_is_reopened_on_the_next_run_on_SQL_Server()
    {
        await AssertReopenAsync(Target.SqlServer);
    }

    // ---- Templates and parameters ----

    [PostgresFact]
    public async Task Template_variables_render_on_PostgreSQL()
    {
        await AssertVariablesAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Template_variables_render_on_SQL_Server()
    {
        await AssertVariablesAsync(Target.SqlServer);
    }

    [PostgresFact]
    public async Task Parameters_bind_by_value_and_inside_a_like_pattern_on_PostgreSQL()
    {
        await AssertParametersAsync(Target.PostgreSql);
    }

    [SqlServerFact]
    public async Task Parameters_bind_by_value_and_inside_a_like_pattern_on_SQL_Server()
    {
        await AssertParametersAsync(Target.SqlServer);
    }

    // ---- Scenarios ----

    private static async Task AssertColumnTypesAsync(Target target)
    {
        string sql = target.Pick(
            """
            select cast(1 as int) as i, cast(9000000000 as bigint) as b, cast(12.50 as decimal(10,2)) as d,
                   N'a' + char(10) + N'b' as t, cast(1 as bit) as f, cast('2024-03-05' as date) as dt,
                   cast('2024-03-05T14:07:09.5' as datetime2) as ts,
                   cast('6F9619FF-8B86-D011-B42D-00C04FC964FF' as uniqueidentifier) as u,
                   cast(0x0102FF as varbinary(10)) as bin, cast(null as int) as n
            """,
            """
            select 1::int4 as i, 9000000000::int8 as b, 12.50::numeric(10,2) as d,
                   'a' || chr(10) || 'b' as t, true as f, date '2024-03-05' as dt,
                   timestamp '2024-03-05 14:07:09.5' as ts, 'a0eebc99-9c0b-4ef8-bb6d-6bb9bd380a11'::uuid as u,
                   '\x0102ff'::bytea as bin, null::int4 as n
            """);
        string guid = target.IsPostgres ? "a0eebc99-9c0b-4ef8-bb6d-6bb9bd380a11" : "6f9619ff-8b86-d011-b42d-00c04fc964ff";

        await using QuerySession session = new(Opener(), target.Spec());
        ExecutionRecorder sink = await RunAsync(session, sql);

        Assert.Null(sink.Summary!.Error);
        ExecutionRecorder.ResultSetRecord set = Assert.Single(sink.ResultSets);
        Assert.Equal(new[] { "i", "b", "d", "t", "f", "dt", "ts", "u", "bin", "n" }, set.Columns.Select(column => column.Name));
        Assert.Single(set.Rows);
        Assert.Equal(1, set.RowCount);
        Assert.False(set.Capped);
        Assert.Equal(
            new[]
            {
                "1", "9000000000", "12.50", "a↵b", "true",
                target.Pick("2024-03-05 00:00:00", "2024-03-05"), // Npgsql returns date as DateOnly, SqlClient as DateTime
                "2024-03-05 14:07:09.5", guid, "0x0102FF", null,
            },
            set.Rows[0].Select(ValueText.Format));
        Assert.Equal(1, set.Rows[0][0]);
        Assert.Null(set.Rows[0][9]);
    }

    private static async Task AssertTwoResultSetsAsync(Target target)
    {
        await using QuerySession session = new(Opener(), target.Spec());
        ExecutionRecorder sink = await RunAsync(session, "select 1 as a; select 'x' as b, 2 as c");

        Assert.Null(sink.Summary!.Error);
        Assert.Equal(2, sink.ResultSets.Count);
        Assert.Equal(new[] { "a" }, sink.ResultSets[0].Columns.Select(column => column.Name));
        Assert.Equal(new[] { "1" }, sink.ResultSets[0].Rows.Select(row => ValueText.Format(row[0])));
        Assert.Equal(new[] { "b", "c" }, sink.ResultSets[1].Columns.Select(column => column.Name));
        Assert.Equal(new[] { "x", "2" }, sink.ResultSets[1].Rows[0].Select(ValueText.Format));
        Assert.True(sink.ResultSets.All(set => set.Ended));
        Assert.Empty(sink.TextsOf(MessageKind.RowsAffected));
    }

    private static async Task AssertRowCapAsync(Target target)
    {
        string sql = target.Pick(
            "with n as (select 1 as i union all select i + 1 from n where i < 12) select i from n option (maxrecursion 100)",
            "select generate_series(1, 12) as i");
        await using QuerySession session = new(Opener(), target.Spec());
        session.RowCap = 5;

        ExecutionRecorder sink = await RunAsync(session, sql);

        Assert.Null(sink.Summary!.Error);
        ExecutionRecorder.ResultSetRecord set = Assert.Single(sink.ResultSets);
        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, set.Rows.Select(row => ValueText.Format(row[0])));
        Assert.Equal(12, set.RowCount);
        Assert.True(set.Capped);
        Assert.True(set.Ended);
        Assert.Empty(sink.TextsOf(MessageKind.RowsAffected));
    }

    private static async Task AssertBatchesAsync(Target target)
    {
        string sql = target.Pick(
            "with n as (select 1 as i union all select i + 1 from n where i < 450) select i from n option (maxrecursion 500)",
            "select generate_series(1, 450) as i");
        await using QuerySession session = new(Opener(), target.Spec());

        ExecutionRecorder sink = await RunAsync(session, sql);

        Assert.Null(sink.Summary!.Error);
        ExecutionRecorder.ResultSetRecord set = Assert.Single(sink.ResultSets);
        Assert.Equal(new[] { 200, 200, 50 }, set.BatchSizes);
        Assert.Equal(450, set.Rows.Count);
        Assert.Equal(450, set.RowCount);
        Assert.False(set.Capped);
    }

    private static async Task AssertServerMessageAsync(Target target, string sql, string expected)
    {
        await using QuerySession session = new(Opener(), target.Spec());

        ExecutionRecorder sink = await RunAsync(session, sql);

        Assert.Null(sink.Summary!.Error);
        Assert.Contains(expected, sink.TextsOf(MessageKind.Info));
    }

    private static async Task AssertErrorLineAsync(Target target)
    {
        // One statement over four lines. A text of several statements is not used here: PostgreSQL counts an error's position within
        // the statement that failed, so its line is wrong for a later statement (see PostgresExecution.ErrorLine).
        const string sql = "select\n  1 as a,\n  dbx_no_such_col as b\nfrom (select 1 as x) t";
        await using QuerySession session = new(Opener(), target.Spec());

        ExecutionRecorder sink = await RunAsync(session, sql, firstLine: 10);

        Assert.False(sink.Summary!.Cancelled);
        Assert.Contains("dbx_no_such_col", sink.Summary.Error);
        Assert.Equal(12, sink.Summary.ErrorLine);
        Assert.Contains(sink.Messages, message => message.Kind == MessageKind.Error && message.Line == 12);
        Assert.Equal(1, sink.FinishedCount);
    }

    private static async Task AssertRowsAffectedAsync(Target target)
    {
        string create = target.Pick("create table #dbx_rows (x int)", "create temp table dbx_rows (x int)");
        await using QuerySession session = new(Opener(), target.Spec());
        await RunAsync(session, create);

        ExecutionRecorder inserted = await RunAsync(session, "insert into " + TempName(target) + " values (1), (2)");
        ExecutionRecorder single = await RunAsync(session, "insert into " + TempName(target) + " values (3)");
        ExecutionRecorder query = await RunAsync(session, "select x from " + TempName(target));

        Assert.Equal(new[] { "(2 rows affected)" }, inserted.TextsOf(MessageKind.RowsAffected));
        Assert.Equal(new[] { "(1 row affected)" }, single.TextsOf(MessageKind.RowsAffected));
        Assert.Empty(query.TextsOf(MessageKind.RowsAffected));
        Assert.Null(query.Summary!.Error);
    }

    private static async Task AssertTempTableAsync(Target target)
    {
        string create = target.Pick("create table #dbx_state (x int); insert into #dbx_state values (1), (2)",
            "create temp table dbx_state (x int); insert into dbx_state values (1), (2)");
        await using QuerySession session = new(Opener(), target.Spec());
        ExecutionRecorder first = await RunAsync(session, create);
        ExecutionRecorder second = await RunAsync(session, "select x from " + target.Pick("#dbx_state", "dbx_state") + " order by x");

        Assert.Null(first.Summary!.Error);
        Assert.Null(second.Summary!.Error);
        Assert.Equal(new[] { "1", "2" }, second.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));
    }

    private static async Task AssertCancelAsync(Target target, string sleepSql)
    {
        await using QuerySession session = new(Opener(), target.Spec());
        using var cancel = new CancellationTokenSource();
        var sink = new ExecutionRecorder();

        Task run = session.RunAsync(sleepSql, 1, sink, cancel.Token);
        cancel.CancelAfter(500);
        Task finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5)));

        Assert.Same(run, finished);
        await run;
        Assert.True(sink.Summary!.Cancelled);
        Assert.Null(sink.Summary.Error);
        Assert.Null(sink.Summary.ErrorLine);
        Assert.Contains("Cancelled.", sink.TextsOf(MessageKind.Info));
        Assert.True(sink.Summary.Elapsed < TimeSpan.FromSeconds(5));

        ExecutionRecorder after = await RunAsync(session, "select 1 as x");
        Assert.Null(after.Summary!.Error);
        Assert.Equal(new[] { "1" }, after.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));
    }

    private static async Task AssertReopenAsync(Target target)
    {
        await using QuerySession session = new(Opener(), target.Spec());
        ExecutionRecorder first = await RunAsync(session, "select 1 as x");
        Assert.Null(first.Summary!.Error);
        var before = session.OpenConnection;
        Assert.NotNull(before);

        await before.CloseAsync();
        ExecutionRecorder second = await RunAsync(session, "select 2 as x");

        Assert.Null(second.Summary!.Error);
        Assert.Equal(new[] { "2" }, second.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));
        Assert.NotSame(before, session.OpenConnection);
        Assert.Equal(System.Data.ConnectionState.Open, session.OpenConnection!.State);
    }

    // The id is null before the first run. After a run it is the id the server reports for the run's own session (idSql selects it), read
    // from the session's connection without a round trip. Dispose clears it.
    private static async Task AssertServerSessionIdAsync(Target target, string idSql)
    {
        await using QuerySession session = new(Opener(), target.Spec());
        Assert.Null(session.ServerSessionId);

        ExecutionRecorder sink = await RunAsync(session, idSql);

        Assert.Null(sink.Summary!.Error);
        int serverId = Convert.ToInt32(sink.ResultSets[0].Rows[0][0]);
        Assert.True(serverId > 0);
        Assert.Equal(serverId, session.ServerSessionId);

        await session.DisposeAsync();
        Assert.Null(session.ServerSessionId);
    }

    private static async Task AssertVariablesAsync(Target target)
    {
        await using QuerySession session = new(Opener(), target.Spec(new KeyValuePair<string, string>("col", "a")));

        ExecutionRecorder sink = await RunAsync(session, "select {{.col}} from (select 1 as {{.col}}) t");

        Assert.Null(sink.Summary!.Error);
        Assert.Equal(new[] { "a" }, sink.ResultSets.Single().Columns.Select(column => column.Name));
        Assert.Equal(new[] { "1" }, sink.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));
    }

    private static async Task AssertParametersAsync(Target target)
    {
        await using QuerySession session = new(Opener(), target.Spec());

        const string plus = "select {{@a}} + 1 as v";
        ParameterValues plusValues = SqlTemplate.Parse(plus).Render(target.Provider.Dialect!, new Dictionary<string, string>()).Parameters.New();
        plusValues.Set("a", 41);
        ExecutionRecorder added = await RunAsync(session, plus, values: plusValues);

        Assert.Null(added.Summary!.Error);
        Assert.Equal(new[] { "42" }, added.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));

        const string like = "select v from (values ('apple'), ('banana')) t(v) where v like %{{@q}}%";
        ParameterValues likeValues = SqlTemplate.Parse(like).Render(target.Provider.Dialect!, new Dictionary<string, string>()).Parameters.New();
        likeValues.Set("q", "an");
        ExecutionRecorder matched = await RunAsync(session, like, values: likeValues);

        Assert.Null(matched.Summary!.Error);
        Assert.Equal(new[] { "banana" }, matched.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));
    }

    // ---- Helpers ----

    private static ConnectionOpener Opener() => new(ConnectionFixtures.Config(null));

    private static string TempName(Target target) => target.Pick("#dbx_rows", "dbx_rows");

    private static async Task<ExecutionRecorder> RunAsync(QuerySession session, string text, int firstLine = 1, ParameterValues? values = null)
    {
        using var limit = new CancellationTokenSource(RunLimit);
        var sink = new ExecutionRecorder();
        await session.RunAsync(text, firstLine, values, sink, limit.Token);
        Assert.Equal(1, sink.FinishedCount);
        return sink;
    }
}
