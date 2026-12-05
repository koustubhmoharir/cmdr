using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Dbx.Core.Tests.Execution;

/// <summary>
/// Tests of the query session that need no database: template and variable errors, the parameter rules, the one-run guard and the
/// parameter binding. Every case here fails before the connection is opened, so no test reaches a server.
/// </summary>
public sealed class QuerySessionTests
{
    private const string UnreachableConnectionString = "Host=unreachable.invalid;Database=none";

    [Fact]
    public async Task Template_error_line_is_the_editor_line_counted_from_the_first_line()
    {
        var sink = new ExecutionRecorder();
        await using var session = Session(KnownProviders.SqlServer);

        await session.RunAsync("select 1\nselect 2\nselect {{a", 10, sink, CancellationToken.None);

        Assert.Equal(1, sink.FinishedCount);
        Assert.False(sink.Summary!.Cancelled);
        Assert.NotNull(sink.Summary.Error);
        Assert.Equal(12, sink.Summary.ErrorLine);
        Assert.Contains(sink.Messages, message => message.Kind == MessageKind.Error && message.Line == 12);
        Assert.Null(session.OpenConnection);
    }

    [Fact]
    public async Task Template_error_on_the_first_line_with_first_line_one_is_line_one()
    {
        var sink = new ExecutionRecorder();
        await using var session = Session(KnownProviders.PostgreSql);

        await session.RunAsync("select {{a\nselect 2", 1, sink, CancellationToken.None);

        Assert.Equal(1, sink.Summary!.ErrorLine);
    }

    [Fact]
    public async Task Missing_variable_names_the_variable_and_the_connection()
    {
        var sink = new ExecutionRecorder();
        await using var session = Session(KnownProviders.SqlServer);

        await session.RunAsync("select {{.col}} from t", 1, sink, CancellationToken.None);

        Assert.Equal(
            "the query uses variable 'col', which connection 'c' does not define in variables",
            sink.Summary!.Error);
        Assert.Null(sink.Summary.ErrorLine);
        Assert.Equal(1, sink.FinishedCount);
        Assert.Null(session.OpenConnection);
    }

    [Fact]
    public async Task Query_with_parameters_is_refused_by_the_public_run()
    {
        var sink = new ExecutionRecorder();
        await using var session = Session(KnownProviders.PostgreSql);

        await session.RunAsync("select {{@a}} + 1", 1, sink, CancellationToken.None);

        Assert.Equal(
            "this query has parameters ({{@name}}); entering parameter values is not available yet",
            sink.Summary!.Error);
        Assert.Null(session.OpenConnection);
    }

    [Fact]
    public async Task Parameter_values_that_were_never_set_are_refused_and_named()
    {
        var sink = new ExecutionRecorder();
        await using var session = Session(KnownProviders.SqlServer);
        ParameterValues values = Render("select {{@b}} + {{@a}}", SqlServerDialect.Instance).Parameters.New();
        values.Set("a", 1);

        await session.RunAsync("select {{@b}} + {{@a}}", 1, values, sink, CancellationToken.None);

        Assert.Equal("parameters not set: b", sink.Summary!.Error);
    }

    [Fact]
    public async Task Parameter_values_made_for_another_query_are_refused()
    {
        var sink = new ExecutionRecorder();
        await using var session = Session(KnownProviders.PostgreSql);
        ParameterValues values = Render("select {{@a}}", PostgresDialect.Instance).Parameters.New();
        values.Set("a", 1);

        await session.RunAsync("select {{@b}}", 1, values, sink, CancellationToken.None);

        Assert.Equal("the parameter values were made for another query", sink.Summary!.Error);
    }

    [Fact]
    public async Task A_second_run_while_one_is_active_throws_and_the_first_still_finishes()
    {
        await using QuerySession session = Session(KnownProviders.SqlServer);
        var other = new ExecutionRecorder();
        Exception? thrown = null;
        var sink = new ExecutionRecorder
        {
            // Called from Finished, while the first run still holds the session.
            OnFinished = summary =>
            {
                try
                {
                    _ = session.RunAsync("select 1", 1, other, CancellationToken.None);
                }
                catch (InvalidOperationException ex)
                {
                    thrown = ex;
                }
            },
        };

        await session.RunAsync("select {{.missing}}", 1, sink, CancellationToken.None);

        Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(0, other.FinishedCount);
        Assert.Equal(1, sink.FinishedCount);

        // The guard is released after the run, so a later run is accepted.
        var later = new ExecutionRecorder();
        await session.RunAsync("select {{.missing}}", 1, later, CancellationToken.None);
        Assert.Equal(1, later.FinishedCount);
    }

    [Fact]
    public async Task A_run_after_dispose_is_refused()
    {
        var session = Session(KnownProviders.PostgreSql);
        await session.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.RunAsync("select 1", 1, new ExecutionRecorder(), CancellationToken.None));
    }

    [Fact]
    public async Task Invalid_row_cap_and_first_line_are_refused()
    {
        await using QuerySession session = Session(KnownProviders.SqlServer);

        Assert.Throws<ArgumentOutOfRangeException>(() => session.RowCap = -1);
        Assert.Equal(10_000, session.RowCap);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.RunAsync("select 1", 0, new ExecutionRecorder(), CancellationToken.None));
    }

    [Fact]
    public void Named_parameters_on_SQL_Server_are_bound_by_name_in_index_order()
    {
        SqlRender render = Render("select {{@a}} + 1 where x like %{{@q}}%", SqlServerDialect.Instance);
        ParameterValues values = render.Parameters.New();
        values.Set("a", 5);
        values.Set("q", "o'b%");
        IReadOnlyList<BoundParameter> bound = values.Bind().Reverse().ToList();

        DbCommand command = SqlClientFactory.Instance.CreateCommand()!;
        ParameterBinder.Add(command, SqlServerDialect.Instance, bound);

        Assert.Equal(2, command.Parameters.Count);
        Assert.Equal("@a", command.Parameters[0].ParameterName);
        Assert.Equal(5, command.Parameters[0].Value);
        Assert.Equal("@q", command.Parameters[1].ParameterName);
        Assert.Equal("%o'b\\%%", command.Parameters[1].Value);
    }

    [Fact]
    public void Positional_parameters_on_PostgreSQL_are_added_unnamed_in_index_order()
    {
        SqlRender render = Render("select {{@a}} + 1 where x like %{{@q}}%", PostgresDialect.Instance);
        ParameterValues values = render.Parameters.New();
        values.Set("a", 5);
        values.Set("q", "o'b%");

        DbCommand command = NpgsqlFactory.Instance.CreateCommand()!;
        ParameterBinder.Add(command, PostgresDialect.Instance, values.Bind());

        Assert.Equal(2, command.Parameters.Count);
        Assert.Equal(string.Empty, command.Parameters[0].ParameterName);
        Assert.Equal(5, command.Parameters[0].Value);
        Assert.Equal(string.Empty, command.Parameters[1].ParameterName);
        Assert.Equal("%o'b\\%%", command.Parameters[1].Value);
    }

    [Fact]
    public void A_null_value_is_sent_as_DBNull()
    {
        SqlRender render = Render("select {{@a}}", SqlServerDialect.Instance);
        ParameterValues values = render.Parameters.New();
        values.Set("a", null);

        DbCommand command = SqlClientFactory.Instance.CreateCommand()!;
        ParameterBinder.Add(command, SqlServerDialect.Instance, values.Bind());

        Assert.Equal("@a", command.Parameters[0].ParameterName);
        Assert.Equal(DBNull.Value, command.Parameters[0].Value);
    }

    [Fact]
    public void Source_lines_count_newlines_and_clamp_the_offset()
    {
        Assert.Equal(1, SourceLines.LineOf("abc", 0));
        Assert.Equal(2, SourceLines.LineOf("ab\ncd", 3));
        Assert.Equal(3, SourceLines.LineOf("a\nb\nc", 4));
        Assert.Equal(2, SourceLines.LineOf("a\nb", 99));
        Assert.Equal(1, SourceLines.LineOf("a\nb", -5));
    }

    private static SqlRender Render(string text, ISqlDialect dialect) =>
        SqlTemplate.Parse(text).Render(dialect, new Dictionary<string, string>());

    private static ConnectionOpener Opener() => new(ConnectionFixtures.Config(null));

    private static QuerySession Session(ProviderInfo provider) => new(Opener(), Spec(provider));

    private static ConnectionSpec Spec(ProviderInfo provider) =>
        new("c", provider.InvariantName, provider, UnreachableConnectionString, [], []);
}
