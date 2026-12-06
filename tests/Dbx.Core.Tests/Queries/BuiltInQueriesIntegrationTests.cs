using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Queries;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;
using Dbx.Core.Tests.Execution;

namespace Dbx.Core.Tests.Queries;

/// <summary>
/// Runs the built-in queries against the dedicated <c>dbx_tests</c> databases. A real table with a unique name is created in the
/// default schema for the run and dropped at the end, so the table parameter has a value. Visible skips when not configured.
/// </summary>
[Collection(CatalogTests.Name)]
public sealed class BuiltInQueriesIntegrationTests
{
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(60);

    [PostgresFact]
    public async Task Every_built_in_runs_with_its_defaults_on_PostgreSQL()
    {
        await AssertEveryBuiltInRunsAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task Every_built_in_runs_with_its_defaults_on_SQL_Server()
    {
        await AssertEveryBuiltInRunsAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    [PostgresFact]
    public async Task Public_run_with_values_binds_the_values_and_a_like_pattern_on_PostgreSQL()
    {
        await AssertPublicRunWithValuesAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task Public_run_with_values_binds_the_values_and_a_like_pattern_on_SQL_Server()
    {
        await AssertPublicRunWithValuesAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    private static async Task AssertEveryBuiltInRunsAsync(ProviderInfo provider, string connectionString)
    {
        bool postgres = provider.InvariantName == KnownProviders.PostgreSql.InvariantName;
        string schema = postgres ? "public" : "dbo";
        string table = "dbx_bi_" + Guid.NewGuid().ToString("N");
        string qualified = schema + "." + provider.Dialect!.QuoteIdentifier(table);
        var spec = new ConnectionSpec(TestDatabases.Database, provider.InvariantName, provider, connectionString, [], []);
        await using var session = new QuerySession(new ConnectionOpener(ConnectionFixtures.Config(null)), spec);

        await RunPlainAsync(session, "create table " + qualified + " (id int not null primary key, label varchar(50) not null, amount decimal(10,2) null)");
        try
        {
            foreach (BuiltInQuery query in BuiltInQueries.For(provider))
            {
                ExecutionRecorder sink = await RunBuiltInAsync(session, spec, query, table);
                Assert.True(sink.Summary!.Error is null, query.Name + ": " + sink.Summary.Error);
                Assert.False(sink.Summary.Cancelled, query.Name + " was cancelled");

                AssertBuiltInResult(provider, query.Name, table, sink);
            }
        }
        finally
        {
            ExecutionRecorder dropped = await RunPlainAsync(session, "drop table " + qualified);
            Assert.Null(dropped.Summary!.Error);
        }
    }

    private static void AssertBuiltInResult(ProviderInfo provider, string name, string table, ExecutionRecorder sink)
    {
        switch (name)
        {
            case "Columns of a table":
                // name | type | nullable | default | ordinal; the type is each server's own spelling.
                List<string> actual = sink.ResultSets.Single().Rows
                    .Select(row => string.Join("|", row.Select(cell => ValueText.Format(cell) ?? "NULL")))
                    .ToList();
                List<string> expected = provider.InvariantName == KnownProviders.PostgreSql.InvariantName
                    ? ["id|integer|false|NULL|1", "label|character varying(50)|false|NULL|2", "amount|numeric(10,2)|true|NULL|3"]
                    : ["id|int|false|NULL|1", "label|varchar(50)|false|NULL|2", "amount|decimal(10,2)|true|NULL|3"];
                Assert.Equal(expected, actual);
                break;

            case "Indexes of a table":
                object?[] index = Assert.Single(sink.ResultSets.Single().Rows);
                Assert.Equal(true, index[2]);
                Assert.Equal(true, index[3]);
                break;

            case "Tables":
                Assert.Contains(table, sink.ResultSets.Single().Rows.Select(row => ValueText.Format(row[1])));
                break;

            case "Sessions":
                // The run's own session is always listed, with or without VIEW SERVER STATE on SQL Server.
                Assert.NotEmpty(sink.ResultSets.Single().Rows);
                break;
        }
    }

    private static async Task AssertPublicRunWithValuesAsync(ProviderInfo provider, string connectionString)
    {
        var spec = new ConnectionSpec(TestDatabases.Database, provider.InvariantName, provider, connectionString, [], []);
        await using var session = new QuerySession(new ConnectionOpener(ConnectionFixtures.Config(null)), spec);

        const string sum = "select {{@a}} + {{@b}} as v";
        ParameterValues sumValues = QueryParameters.Values(sum, spec, [("a", ParameterInput.Parse(ParameterType.Int, "41")), ("b", 1L)]);
        using var first = new CancellationTokenSource(RunLimit);
        var added = new ExecutionRecorder();
        await session.RunAsync(sum, 1, sumValues, added, first.Token);

        Assert.Null(added.Summary!.Error);
        Assert.Equal(new[] { "42" }, added.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));

        const string like = "select v from (values ('apple'), ('banana'), ('O''Brien')) t(v) where v like %{{@q}}%";
        ParameterValues likeValues = QueryParameters.Values(like, spec, [("q", "an")]);
        using var second = new CancellationTokenSource(RunLimit);
        var matched = new ExecutionRecorder();
        await session.RunAsync(like, 1, likeValues, matched, second.Token);

        Assert.Null(matched.Summary!.Error);
        Assert.Equal(new[] { "banana" }, matched.ResultSets.Single().Rows.Select(row => ValueText.Format(row[0])));
    }

    private static async Task<ExecutionRecorder> RunBuiltInAsync(QuerySession session, ConnectionSpec spec, BuiltInQuery query, string table)
    {
        // Each declared parameter takes its default; one without a default takes the temporary table's name.
        IReadOnlyList<ParameterField> fields = QueryParameters.Fields(query.Sql, spec, query.Parameters);
        var pairs = fields
            .Select(field => (field.Name, field.Spec.HasDefault ? field.Spec.Default : (object?)table))
            .ToList();
        ParameterValues values = QueryParameters.Values(query.Sql, spec, pairs);

        var sink = new ExecutionRecorder();
        using var limit = new CancellationTokenSource(RunLimit);
        await session.RunAsync(query.Sql, 1, values, sink, limit.Token);
        Assert.Equal(1, sink.FinishedCount);
        return sink;
    }

    private static async Task<ExecutionRecorder> RunPlainAsync(QuerySession session, string text)
    {
        var sink = new ExecutionRecorder();
        using var limit = new CancellationTokenSource(RunLimit);
        await session.RunAsync(text, 1, sink, limit.Token);
        Assert.Equal(1, sink.FinishedCount);
        return sink;
    }
}
