using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Queries;
using Dbx.Core.Schema;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;
using Oracle.ManagedDataAccess.Client;

namespace Dbx.Core.Tests.Execution;

public sealed class OracleTests
{
    [Fact]
    public void Named_login_prompts_only_when_password_missing()
    {
        ProviderInfo provider = KnownProviders.Oracle;
        Assert.Same(OracleDialect.Instance, provider.Dialect);
        Assert.IsType<OracleClientFactory>(provider.Factory);
        const string login = "Data Source=oracle:1521/FREEPDB1;User Id=app";
        Assert.Equal(new PasswordNeed("app"), PasswordRequirement.Check(provider, login));
        Assert.Null(PasswordRequirement.Check(provider, login + ";Password=secret"));
        Assert.Null(PasswordRequirement.Check(provider, "User Id=/;Data Source=db"));
        Assert.Equal(login + ";Password=********", ConnectionStringMask.Mask(provider, login + ";Password=secret"));
    }

    [Fact]
    public void Binder_uses_named_parameters_for_repeated_binds()
    {
        const string sql = "select {{@a}} + {{@b}} + {{@a}} from dual";
        ParameterValues values = SqlTemplate.Parse(sql).Render(OracleDialect.Instance, new Dictionary<string, string>()).Parameters.New();
        values.Set("a", 20);
        values.Set("b", 2);
        using var command = new OracleCommand();
        ParameterBinder.Add(command, OracleDialect.Instance, values.Bind());
        Assert.True(command.BindByName);
        Assert.Equal(2, command.Parameters.Count);
        Assert.Equal(":a", command.Parameters[0].ParameterName);
        Assert.Equal(20, command.Parameters[0].Value);
        Assert.Equal(":b", command.Parameters[1].ParameterName);
        Assert.Equal(2, command.Parameters[1].Value);
    }

    private sealed class OracleFactAttribute : FactAttribute
    {
        public OracleFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DBX_TEST_ORACLE")))
            {
                Skip = "Set DBX_TEST_ORACLE to an Oracle connection string to run this test.";
            }
        }
    }

    [OracleFact]
    public async Task Connection_test_reports_server_version()
    {
        var (spec, opener) = Setup();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        ConnectionTestResult result = await opener.TestAsync(spec, limit.Token);
        Assert.NotEmpty(result.ServerVersion);
    }

    [OracleFact]
    public async Task Session_binds_repeated_parameters_by_name()
    {
        var (spec, opener) = Setup();
        await using var session = new QuerySession(opener, spec);
        const string sql = "select {{@a}} + {{@b}} + {{@a}} from dual";
        ParameterValues values = SqlTemplate.Parse(sql).Render(OracleDialect.Instance, spec.VariableMap).Parameters.New();
        values.Set("a", 20);
        values.Set("b", 2);
        var sink = new ExecutionRecorder();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await session.RunAsync(sql, 1, values, sink, limit.Token);
        Assert.Null(sink.Summary!.Error);
        Assert.Equal("42", ValueText.Format(sink.ResultSets.Single().Rows.Single()[0]));
    }

    [OracleFact]
    public async Task Catalog_and_schema_loader_read_dual()
    {
        var (spec, opener) = Setup();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using OpenedConnection opened = await opener.OpenAsync(spec, limit.Token);
        IObjectCatalog catalog = ObjectCatalogs.For(KnownProviders.Oracle);
        CatalogListing listing = await catalog.ListObjectsAsync(opened.Connection, 100, limit.Token);
        Assert.InRange(listing.Objects.Count, 0, 100);
        var dual = new CatalogObjectRef("SYS", "DUAL");
        var details = await catalog.LoadDetailsAsync(opened.Connection, [dual], limit.Token);
        Assert.Equal("DUMMY", details[dual].Columns!.Single().Name);
        var loader = new SchemaLoader(opener);
        DbSchema schema = await loader.LoadObjectsAsync(spec, limit.Token);
        Assert.Single(schema.SearchPath);
        var schemaDual = new SchemaObject("SYS", "DUAL", SchemaObjectKind.Table);
        var columns = await loader.LoadColumnsAsync(spec, [schemaDual], limit.Token);
        Assert.Contains(columns[schemaDual], column => column.Name == "DUMMY");
    }

    [OracleFact]
    public async Task All_oracle_builtins_execute()
    {
        var (spec, opener) = Setup();
        await using var session = new QuerySession(opener, spec);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var queries = BuiltInQueries.For(KnownProviders.Oracle);
        Assert.Equal(6, queries.Count);
        foreach (var query in queries)
        {
            ParameterValues values = SqlTemplate.Parse(query.Sql).Render(OracleDialect.Instance, spec.VariableMap).Parameters.New();
            if (query.Parameters.Count > 0)
            {
                values.Set("table_name", "DUAL");
            }

            var sink = new ExecutionRecorder();
            await session.RunAsync(query.Sql, 1, values, sink, limit.Token);
            Assert.Null(sink.Summary!.Error);
        }
    }

    private static (ConnectionSpec Spec, ConnectionOpener Opener) Setup()
    {
        var builder = new OracleConnectionStringBuilder(Environment.GetEnvironmentVariable("DBX_TEST_ORACLE")!);
        var password = new SessionPassword(builder.Password);
        builder.Remove("Password");
        ProviderInfo provider = KnownProviders.Oracle;
        var spec = new ConnectionSpec("oracle", provider.InvariantName, provider, builder.ConnectionString, [], []) { Password = password };
        return (spec, new ConnectionOpener(ConnectionFixtures.Config(null)));
    }
}
