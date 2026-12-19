using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Queries;
using Dbx.Core.Templates;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Tests.Queries;

/// <summary>
/// Static checks of the built-in queries: their names and order, that each parses as a template, that its declared parameters are
/// exactly the template's parameters, and the declared defaults. The names are listed here as literals, not read back from the code.
/// </summary>
public sealed class BuiltInQueriesTests
{
    private static readonly string[] PostgresNames =
    [
        "Columns of a table",
        "Functions and procedures",
        "Indexes of a table",
        "Table sizes",
        "Tables",
        "Views",
    ];

    private static readonly string[] SqlServerNames =
    [
        "Columns of a table",
        "Indexes of a table",
        "Procedures and functions",
        "Table row counts",
        "Tables",
        "Views",
    ];

    private static readonly ProviderInfo Unknown = new("Plain.Test", "Plain", [], null, SqlClientFactory.Instance);

    [Fact]
    public void PostgreSQL_has_the_six_queries_by_name()
    {
        Assert.Equal(PostgresNames, BuiltInQueries.For(KnownProviders.PostgreSql).Select(query => query.Name));
    }

    [Fact]
    public void SQL_Server_has_the_six_queries_by_name()
    {
        Assert.Equal(SqlServerNames, BuiltInQueries.For(KnownProviders.SqlServer).Select(query => query.Name));
    }

    [Fact]
    public void Oracle_has_the_six_queries_by_name()
    {
        Assert.Equal(PostgresNames, BuiltInQueries.For(KnownProviders.Oracle).Select(query => query.Name));
    }

    [Fact]
    public void A_provider_without_built_in_queries_has_none()
    {
        Assert.Empty(BuiltInQueries.For(Unknown));
    }

    [Theory]
    [InlineData("Npgsql")]
    [InlineData("npgsql")]
    [InlineData("Microsoft.Data.SqlClient")]
    [InlineData("oracle.manageddataaccess.client")]
    public void The_provider_is_matched_by_its_invariant_name_ignoring_case(string invariantName)
    {
        var provider = new ProviderInfo(invariantName, "x", [], null, SqlClientFactory.Instance);
        Assert.NotEmpty(BuiltInQueries.For(provider));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Names_are_unique_and_ordered_within_each_provider(int providerIndex)
    {
        IReadOnlyList<BuiltInQuery> queries = BuiltInQueries.For(ProviderAt(providerIndex));
        List<string> names = queries.Select(query => query.Name).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(names.OrderBy(name => name, StringComparer.Ordinal).ToList(), names);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Every_built_in_parses_and_its_declared_parameters_are_exactly_the_template_parameters(int providerIndex)
    {
        ProviderInfo provider = ProviderAt(providerIndex);
        foreach (BuiltInQuery query in BuiltInQueries.For(provider))
        {
            SqlRender render = SqlTemplate.Parse(query.Sql).Render(provider.Dialect!, new Dictionary<string, string>());

            Assert.Empty(render.MissingVariables);
            Assert.Empty(render.UnusedVariables);
            Assert.Equal(render.Parameters.Names, query.Parameters.Select(parameter => parameter.Name));
            Assert.Equal(query.Parameters.Count, query.Parameters.Select(parameter => parameter.Name).Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void Columns_and_indexes_take_a_schema_with_its_default_and_a_table_without_one()
    {
        AssertTableParameters(KnownProviders.PostgreSql, "public");
        AssertTableParameters(KnownProviders.SqlServer, "dbo");
    }

    [Fact]
    public void Oracle_columns_and_indexes_take_only_a_table_parameter()
    {
        foreach (string name in new[] { "Columns of a table", "Indexes of a table" })
        {
            BuiltInQuery query = BuiltInQueries.For(KnownProviders.Oracle).Single(item => item.Name == name);
            Assert.Equal(new[] { new ParameterSpec("table_name", ParameterType.Text, false, null, false) }, query.Parameters);
        }
    }

    [Fact]
    public void Queries_without_parameters_declare_none()
    {
        foreach (ProviderInfo provider in new[] { KnownProviders.PostgreSql, KnownProviders.SqlServer, KnownProviders.Oracle })
        {
            foreach (BuiltInQuery query in BuiltInQueries.For(provider).Where(query => !query.Name.Contains(" of a table", StringComparison.Ordinal)))
            {
                Assert.Empty(query.Parameters);
            }
        }
    }

    [Fact]
    public void Fields_of_a_built_in_are_its_declared_parameters()
    {
        var spec = new ConnectionSpec("c", "Npgsql", KnownProviders.PostgreSql, "Host=unused", [], []);
        BuiltInQuery columns = BuiltInQueries.For(KnownProviders.PostgreSql).Single(query => query.Name == "Columns of a table");

        IReadOnlyList<ParameterField> fields = QueryParameters.Fields(columns.Sql, spec, columns.Parameters);

        Assert.Equal(columns.Parameters, fields.Select(field => field.Spec));
    }

    private static void AssertTableParameters(ProviderInfo provider, string defaultSchema)
    {
        foreach (string name in new[] { "Columns of a table", "Indexes of a table" })
        {
            BuiltInQuery query = BuiltInQueries.For(provider).Single(item => item.Name == name);
            Assert.Equal(
                new[]
                {
                    new ParameterSpec("schema", ParameterType.Text, true, defaultSchema, false),
                    new ParameterSpec("table", ParameterType.Text, false, null, false),
                },
                query.Parameters);
        }
    }

    private static ProviderInfo ProviderAt(int index) => index switch { 0 => KnownProviders.PostgreSql, 1 => KnownProviders.SqlServer, _ => KnownProviders.Oracle };
}
