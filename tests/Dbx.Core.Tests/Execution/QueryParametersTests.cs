using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Tests.Execution;

/// <summary>
/// Tests of the fields and values of a query's parameters: order, declared and undeclared parameters, LIKE counted once, and the
/// cases where there are no fields or the values are refused.
/// </summary>
public sealed class QueryParametersTests
{
    private static readonly ProviderInfo NoDialect = new("Plain.Test", "Plain", [], null, SqlClientFactory.Instance);

    [Fact]
    public void Fields_are_one_per_distinct_parameter_in_first_seen_order()
    {
        ConnectionSpec spec = Spec(KnownProviders.PostgreSql);

        IReadOnlyList<ParameterField> fields = QueryParameters.Fields(
            "select {{@b}}, {{@a}} from t where x = {{@b}} and y like %{{@q}}%", spec, []);

        Assert.Equal(new[] { "b", "a", "q" }, fields.Select(field => field.Name));
    }

    [Fact]
    public void An_undeclared_parameter_is_text_with_no_default_and_not_nullable()
    {
        IReadOnlyList<ParameterField> fields = QueryParameters.Fields("select {{@a}}", Spec(KnownProviders.SqlServer), []);

        ParameterSpec spec = Assert.Single(fields).Spec;
        Assert.Equal(new ParameterSpec("a", ParameterType.Text, false, null, false), spec);
    }

    [Fact]
    public void A_declared_parameter_takes_its_declared_spec_and_matching_is_ordinal()
    {
        var declared = new[]
        {
            new ParameterSpec("a", ParameterType.Int, true, 5L, true),
            new ParameterSpec("A", ParameterType.Date, false, null, false),
        };

        IReadOnlyList<ParameterField> fields = QueryParameters.Fields("select {{@a}}, {{@b}}", Spec(KnownProviders.PostgreSql), declared);

        Assert.Equal(new[] { "a", "b" }, fields.Select(field => field.Name));
        Assert.Equal(declared[0], fields[0].Spec);
        Assert.Equal(new ParameterSpec("b", ParameterType.Text, false, null, false), fields[1].Spec);
    }

    [Fact]
    public void A_like_parameter_used_in_several_forms_is_one_field()
    {
        IReadOnlyList<ParameterField> fields = QueryParameters.Fields(
            "select {{@q}} where x like %{{@q}}% or y like {{@q}}%", Spec(KnownProviders.PostgreSql), []);

        Assert.Equal(new[] { "q" }, fields.Select(field => field.Name));
    }

    [Fact]
    public void A_provider_without_a_dialect_has_no_fields_and_refuses_values()
    {
        ConnectionSpec spec = Spec(NoDialect);

        Assert.Empty(QueryParameters.Fields("select @a", spec, []));
        DbxException error = Assert.Throws<DbxException>(() => QueryParameters.Values("select @a", spec, []));
        Assert.Equal("provider Plain has no SQL dialect, so its queries take no parameters", error.Message);
    }

    [Fact]
    public void A_template_error_gives_no_fields()
    {
        Assert.Empty(QueryParameters.Fields("select {{@a", Spec(KnownProviders.PostgreSql), []));
    }

    [Fact]
    public void A_missing_variable_gives_no_fields_and_refuses_values()
    {
        ConnectionSpec spec = Spec(KnownProviders.PostgreSql);
        const string text = "select {{.missing}}, {{@a}}";

        Assert.Empty(QueryParameters.Fields(text, spec, []));
        DbxException error = Assert.Throws<DbxException>(() => QueryParameters.Values(text, spec, [("a", 1L)]));
        Assert.Equal("the query uses variable 'missing', which connection 'c' does not define in variables", error.Message);
    }

    [Fact]
    public void Values_are_bound_in_the_order_of_the_sql_parameters()
    {
        ParameterValues values = QueryParameters.Values(
            "select {{@b}}, {{@a}}",
            Spec(KnownProviders.PostgreSql),
            [("a", 1L), ("b", "x")]);

        // The slots follow first use in the text: b, then a.
        IReadOnlyList<BoundParameter> bound = values.Bind();
        Assert.Equal(new[] { 0, 1 }, bound.Select(parameter => parameter.Index));
        Assert.Equal("x", bound[0].Value);
        Assert.Equal(1L, bound[1].Value);
    }

    [Fact]
    public void Values_name_an_unknown_parameter()
    {
        DbxException error = Assert.Throws<DbxException>(() => QueryParameters.Values(
            "select {{@a}}", Spec(KnownProviders.SqlServer), [("a", 1L), ("zz", 2L)]));

        Assert.Equal("the query has no parameter 'zz'", error.Message);
    }

    [Fact]
    public void Values_name_the_parameters_that_have_no_value_sorted()
    {
        DbxException error = Assert.Throws<DbxException>(() => QueryParameters.Values(
            "select {{@c}}, {{@a}}, {{@b}}", Spec(KnownProviders.SqlServer), [("c", 1L)]));

        Assert.Equal("parameters not set: a, b", error.Message);
    }

    [Fact]
    public void Values_refuse_a_name_given_twice()
    {
        DbxException error = Assert.Throws<DbxException>(() => QueryParameters.Values(
            "select {{@a}}", Spec(KnownProviders.SqlServer), [("a", 1L), ("a", 2L)]));

        Assert.Equal("the parameter 'a' is given more than once", error.Message);
    }

    [Fact]
    public void A_like_parameter_refuses_a_value_that_is_not_text()
    {
        DbxException error = Assert.Throws<DbxException>(() => QueryParameters.Values(
            "select x like %{{@q}}%", Spec(KnownProviders.PostgreSql), [("q", 5L)]));

        Assert.Equal("the value of parameter 'q' is used in a LIKE pattern and must be text", error.Message);
    }

    [Fact]
    public void A_like_value_keeps_its_apostrophes_in_the_bound_value()
    {
        ParameterValues values = QueryParameters.Values(
            "select x like %{{@q}}%", Spec(KnownProviders.PostgreSql), [("q", "O'Brien")]);

        Assert.Equal("%O'Brien%", Assert.Single(values.Bind()).Value);
    }

    private static ConnectionSpec Spec(ProviderInfo provider) =>
        new("c", provider.InvariantName, provider, "Host=unused", [new KeyValuePair<string, string>("schema", "sk")], []);
}
