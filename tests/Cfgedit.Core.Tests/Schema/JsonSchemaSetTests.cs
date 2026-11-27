using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>Hand-written cases for the schema engine: compile errors and their positions, the limits, error locations, the dialect rules, and the remote failure.</summary>
public sealed class JsonSchemaSetTests
{
    private const string RootUri = "http://cfgedit.invalid/schema.json";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static JsonSchemaSet Set(
        string schema,
        SchemaDialect defaultDialect = SchemaDialect.Draft7,
        IReadOnlyDictionary<string, string>? remotes = null)
    {
        var documents = new Dictionary<string, string> { [RootUri] = schema };
        var sources = new List<ISchemaSource> { new MapSchemaSource(documents) };
        if (remotes is not null)
        {
            sources.Add(new MapSchemaSource(remotes));
        }

        sources.Add(new EmbeddedSchemaSource());
        return JsonSchemaSet.Load(new Uri(RootUri), new SchemaResolver(sources), defaultDialect);
    }

    private static Instance Value(string json) => InstanceView.FromDocument(ModelTestSupport.Parse(json, StrictJson))!;

    private static EvaluationResult Evaluate(JsonSchemaSet set, string json) => JsonSchemaEvaluator.Evaluate(set, Value(json));

    // ----- Compile errors -----

    [Fact]
    public void A_bad_keyword_value_is_reported_at_the_keyword_key()
    {
        // The key "minimum" starts at offset 1, which is column 2 of line 1.
        JsonSchemaSet set = Set("{\"minimum\": \"x\"}");

        CfgeditException error = Assert.Throws<CfgeditException>(() => Evaluate(set, "1"));

        Assert.Equal("minimum must be a number", error.Message);
        Assert.Equal(RootUri, error.Path);
        Assert.Equal(1, error.Line);
        Assert.Equal(2, error.Column);
    }

    [Fact]
    public void A_bad_keyword_on_a_later_line_is_reported_at_its_own_line_and_column()
    {
        JsonSchemaSet set = Set("{\n  \"type\": \"integer\",\n  \"maxLength\": -1\n}");

        CfgeditException error = Assert.Throws<CfgeditException>(() => Evaluate(set, "1"));

        Assert.Equal("maxLength must be a non-negative integer", error.Message);
        Assert.Equal(RootUri, error.Path);
        Assert.Equal(3, error.Line);
        Assert.Equal(3, error.Column);
    }

    [Fact]
    public void An_invalid_regular_expression_is_a_compile_error_at_its_keyword()
    {
        JsonSchemaSet set = Set("{\"pattern\": \"(\"}");

        CfgeditException error = Assert.Throws<CfgeditException>(() => Evaluate(set, "\"a\""));

        Assert.StartsWith("pattern is not a valid regular expression", error.Message, StringComparison.Ordinal);
        Assert.Equal(RootUri, error.Path);
        Assert.Equal(1, error.Line);
        Assert.Equal(2, error.Column);
    }

    [Fact]
    public void A_boolean_schema_is_a_compile_error_in_draft4()
    {
        JsonSchemaSet set = Set("{\"properties\": {\"a\": true}}", SchemaDialect.Draft4);

        CfgeditException error = Assert.Throws<CfgeditException>(() => Evaluate(set, "{}"));

        Assert.Contains("draft-04 has no boolean schemas", error.Message, StringComparison.Ordinal);
        Assert.Equal(RootUri, error.Path);
    }

    [Fact]
    public void A_boolean_schema_is_accepted_in_draft6_and_later()
    {
        JsonSchemaSet set = Set("{\"properties\": {\"a\": false}}", SchemaDialect.Draft6);

        Assert.False(Evaluate(set, "{\"a\": 1}").IsValid);
        Assert.True(Evaluate(set, "{\"b\": 1}").IsValid);
    }

    [Fact]
    public void A_root_that_is_not_a_schema_is_rejected_when_loaded()
    {
        CfgeditException error = Assert.Throws<CfgeditException>(() => Set("[1]"));

        Assert.Equal(RootUri, error.Path);
        Assert.Equal(1, error.Line);
        Assert.Equal(1, error.Column);
    }

    [Fact]
    public void Malformed_schema_json_is_a_parse_error_at_load()
    {
        CfgeditException error = Assert.Throws<CfgeditException>(() => Set("{\"minimum\": }"));

        Assert.Equal(RootUri, error.Path);
        Assert.NotNull(error.Line);
    }

    // ----- Limits -----

    [Fact]
    public void A_root_reference_to_itself_is_a_recursion_limit()
    {
        JsonSchemaSet set = Set("{\"$ref\": \"#\"}");

        SchemaLimitException error = Assert.Throws<SchemaLimitException>(() => Evaluate(set, "1"));

        Assert.StartsWith("schema recursion at", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_schema_that_reenters_a_place_on_the_same_value_through_a_chain_is_a_recursion_limit()
    {
        JsonSchemaSet set = Set("{\"definitions\": {\"a\": {\"$ref\": \"#/definitions/b\"}, \"b\": {\"$ref\": \"#/definitions/a\"}}, \"$ref\": \"#/definitions/a\"}");

        Assert.Throws<SchemaLimitException>(() => Evaluate(set, "1"));
    }

    [Fact]
    public void A_recursion_into_a_child_value_is_not_a_limit()
    {
        // The same place is entered on a smaller value, which is finite.
        JsonSchemaSet set = Set("{\"properties\": {\"foo\": {\"$ref\": \"#\"}}, \"additionalProperties\": false}");

        Assert.True(Evaluate(set, "{\"foo\": {\"foo\": {}}}").IsValid);
    }

    [Fact]
    public void A_step_budget_of_100_stops_a_nested_anyOf()
    {
        // S(0) is {"type":"string"} and S(d) is {"anyOf":[S(d-1),S(d-1),S(d-1)]}. Every branch fails for a number, so S(4) evaluates 121 keywords.
        JsonSchemaSet set = Set(NestedAnyOf(4));

        Assert.Throws<SchemaLimitException>(() => JsonSchemaEvaluator.Evaluate(set, Value("1"), 100));
    }

    [Fact]
    public void The_same_nested_anyOf_fits_a_larger_budget_and_reports_its_errors()
    {
        JsonSchemaSet set = Set(NestedAnyOf(4));

        EvaluationResult result = JsonSchemaEvaluator.Evaluate(set, Value("1"), 1000);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.Equal("anyOf", result.Errors[0].Keyword);
    }

    private static string NestedAnyOf(int depth)
    {
        string schema = "{\"type\":\"string\"}";
        for (int level = 0; level < depth; level++)
        {
            schema = "{\"anyOf\":[" + schema + "," + schema + "," + schema + "]}";
        }

        return schema;
    }

    // ----- Error locations -----

    [Fact]
    public void An_error_through_a_reference_has_its_instance_location_keyword_location_and_absolute_location()
    {
        JsonSchemaSet set = Set("{\"properties\": {\"a\": {\"$ref\": \"#/definitions/n\"}}, \"definitions\": {\"n\": {\"minimum\": 5}}}");

        EvaluationResult result = Evaluate(set, "{\"a\": 3}");

        Assert.False(result.IsValid);
        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("/a", error.InstanceLocation);
        Assert.Equal("/properties/a/$ref/minimum", error.KeywordLocation);
        Assert.Equal(new Uri(RootUri + "#/definitions/n/minimum"), error.AbsoluteKeywordLocation);
        Assert.Equal("minimum", error.Keyword);
        Assert.Equal("5", error.Detail.Limit);
        Assert.Equal("3", error.Instance.NumberText);
    }

    [Fact]
    public void Errors_are_collected_across_keywords_and_the_root_instance_location_is_empty()
    {
        // Three keywords fail on "abc". Each reports, in table order (type, maxLength, pattern).
        JsonSchemaSet set = Set("{\"maxLength\": 1, \"pattern\": \"^z\", \"type\": \"number\"}");

        EvaluationResult result = Evaluate(set, "\"abc\"");

        Assert.False(result.IsValid);
        Assert.Equal(["type", "maxLength", "pattern"], result.Errors.Select(error => error.Keyword).ToArray());
        Assert.All(result.Errors, error => Assert.Equal("", error.InstanceLocation));
        Assert.Equal("/maxLength", result.Errors[1].KeywordLocation);
    }

    [Fact]
    public void A_not_reports_one_error_when_its_subschema_passes_and_nothing_else()
    {
        JsonSchemaSet set = Set("{\"not\": {\"type\": \"string\", \"minLength\": 9}}");

        // The subschema fails on "abc" (too short), so "not" passes and its errors are not reported.
        Assert.True(Evaluate(set, "\"abc\"").IsValid);

        // The subschema passes on a long string, so "not" fails with one error.
        EvaluationResult result = Evaluate(set, "\"abcdefghijk\"");
        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("not", error.Keyword);
        Assert.Equal("/not", error.KeywordLocation);
    }

    [Fact]
    public void A_oneOf_reports_its_branches_and_the_passing_ones()
    {
        JsonSchemaSet set = Set("{\"oneOf\": [{\"type\": \"string\"}, {\"minimum\": 0}, {\"type\": \"number\"}]}");

        EvaluationResult result = Evaluate(set, "5");

        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("oneOf", error.Keyword);
        Assert.Equal(new[] { 1, 2 }, error.Detail.ValidBranches);
        Assert.Equal(3, error.Detail.Branches.Count);
        Assert.Single(error.Detail.Branches[0]);
    }

    [Fact]
    public void The_draft4_integer_rule_rejects_1_0_and_draft6_accepts_it()
    {
        JsonSchemaSet draft4 = Set("{\"type\": \"integer\"}", SchemaDialect.Draft4);
        JsonSchemaSet draft6 = Set("{\"type\": \"integer\"}", SchemaDialect.Draft6);

        Assert.False(Evaluate(draft4, "1.0").IsValid);
        Assert.True(Evaluate(draft4, "1").IsValid);
        Assert.True(Evaluate(draft6, "1.0").IsValid);
        Assert.False(Evaluate(draft6, "1.5").IsValid);
    }

    // ----- Dialects and documents -----

    [Theory]
    [InlineData("http://json-schema.org/draft-04/schema#", SchemaDialect.Draft4)]
    [InlineData("http://json-schema.org/draft-04/schema", SchemaDialect.Draft4)]
    [InlineData("http://json-schema.org/draft-06/schema#", SchemaDialect.Draft6)]
    [InlineData("http://json-schema.org/draft-07/schema", SchemaDialect.Draft7)]
    [InlineData("https://json-schema.org/draft/2019-09/schema", SchemaDialect.Draft201909)]
    [InlineData("https://json-schema.org/draft/2020-12/schema#", SchemaDialect.Draft202012)]
    [InlineData("http://example.com/custom#", SchemaDialect.Draft4)]
    public void The_root_dialect_comes_from_its_schema_or_the_default(string schemaUri, SchemaDialect expected)
    {
        // The default is draft-04, so an unrecognised $schema shows as draft-04.
        JsonSchemaSet set = Set("{\"$schema\": \"" + schemaUri + "\"}", SchemaDialect.Draft4);

        Assert.Equal(expected, set.Dialect);
    }

    [Fact]
    public void A_custom_meta_schema_that_requires_an_unknown_vocabulary_is_refused_when_loaded()
    {
        const string metaUri = "http://localhost:1234/meta/requires-unknown.json";

        // The unknown vocabulary is on line 6, at the quote that starts its key (column 5).
        var remotes = new Dictionary<string, string>
        {
            [metaUri] = "{\n  \"$schema\": \"https://json-schema.org/draft/2020-12/schema\",\n  \"$id\": \"" + metaUri + "\",\n"
                + "  \"$vocabulary\": {\n"
                + "    \"https://json-schema.org/draft/2020-12/vocab/core\": true,\n"
                + "    \"http://example.com/vocab/custom\": true\n"
                + "  }\n}",
        };

        CfgeditException error = Assert.Throws<CfgeditException>(() =>
            Set("{\"$schema\": \"" + metaUri + "\"}", SchemaDialect.Draft202012, remotes));

        Assert.Equal(metaUri, error.Path);
        Assert.Contains("http://example.com/vocab/custom", error.Message, StringComparison.Ordinal);
        Assert.Equal(6, error.Line);
        Assert.Equal(5, error.Column);
    }

    [Fact]
    public void A_custom_meta_schema_without_the_validation_vocabulary_ignores_minimum()
    {
        const string metaUri = "http://localhost:1234/meta/no-validation.json";
        var remotes = new Dictionary<string, string>
        {
            [metaUri] = "{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\", \"$id\": \"" + metaUri + "\","
                + " \"$vocabulary\": {\"https://json-schema.org/draft/2020-12/vocab/applicator\": true,"
                + " \"https://json-schema.org/draft/2020-12/vocab/core\": true}, \"$dynamicAnchor\": \"meta\","
                + " \"allOf\": [{\"$ref\": \"https://json-schema.org/draft/2020-12/meta/applicator\"},"
                + " {\"$ref\": \"https://json-schema.org/draft/2020-12/meta/core\"}]}",
        };
        JsonSchemaSet set = Set(
            "{\"$schema\": \"" + metaUri + "\", \"minimum\": 10, \"required\": [\"x\"],"
            + " \"properties\": {\"n\": {\"minimum\": 10}}, \"additionalProperties\": false}",
            SchemaDialect.Draft202012,
            remotes);

        // minimum and required are validation keywords, so they are not compiled. The applicator keywords still apply.
        Assert.True(Evaluate(set, "1").IsValid);
        Assert.True(Evaluate(set, "{\"n\": 1}").IsValid);
        Assert.False(Evaluate(set, "{\"z\": 1}").IsValid);
    }

    [Fact]
    public void unevaluatedProperties_sees_the_properties_of_a_referenced_schema()
    {
        JsonSchemaSet set = Set(
            "{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\","
            + " \"$defs\": {\"base\": {\"properties\": {\"a\": {\"type\": \"string\"}}}},"
            + " \"$ref\": \"#/$defs/base\", \"unevaluatedProperties\": false}");

        Assert.True(Evaluate(set, "{\"a\": \"x\"}").IsValid);

        EvaluationResult result = Evaluate(set, "{\"a\": \"x\", \"b\": 1}");

        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("unevaluatedProperties", error.Keyword);
        Assert.Equal(new[] { "b" }, error.Detail.Names);
    }

    [Fact]
    public void A_dynamicRef_resolves_to_the_outermost_dynamic_anchor_and_reports_its_locations()
    {
        // The array's items are checked by the root.json's "#item", which the outer schema overrides with its own dynamic anchor.
        var remotes = new Dictionary<string, string>
        {
            ["https://example.com/root.json"] =
                "{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\", \"$id\": \"https://example.com/root.json\","
                + " \"$dynamicAnchor\": \"item\", \"type\": \"array\", \"items\": {\"$dynamicRef\": \"#item\"}}",
        };
        const string schema = "{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\", \"$id\": \"https://example.com/strict.json\","
            + " \"$ref\": \"https://example.com/root.json\", \"$defs\": {\"int\": {\"$dynamicAnchor\": \"item\", \"type\": \"integer\"}}}";
        JsonSchemaSet set = Set(schema, SchemaDialect.Draft202012, remotes);

        Assert.True(Evaluate(set, "[1, 2]").IsValid);

        EvaluationResult result = Evaluate(set, "[1, \"a\"]");

        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("/1", error.InstanceLocation);
        Assert.Equal("/$ref/items/$dynamicRef/type", error.KeywordLocation);
        Assert.Equal(new Uri(RootUri + "#/$defs/int/type"), error.AbsoluteKeywordLocation);
        Assert.Equal("type", error.Keyword);
    }

    [Fact]
    public void A_reference_to_a_missing_document_is_a_schema_not_found_error()
    {
        JsonSchemaSet set = Set("{\"$ref\": \"http://localhost:1234/missing.json\"}");

        CfgeditException error = Assert.Throws<CfgeditException>(() => Evaluate(set, "1"));

        Assert.Equal("schema not found: http://localhost:1234/missing.json", error.Message);
        Assert.Equal("http://localhost:1234/missing.json", error.Path);
    }

    [Fact]
    public void A_reference_to_a_remote_document_is_loaded_through_the_resolver()
    {
        var remotes = new Dictionary<string, string> { ["http://localhost:1234/int.json"] = "{\"type\": \"integer\"}" };
        JsonSchemaSet set = Set("{\"$ref\": \"http://localhost:1234/int.json\"}", SchemaDialect.Draft7, remotes);

        Assert.True(Evaluate(set, "3").IsValid);
        Assert.False(Evaluate(set, "\"x\"").IsValid);
    }

    [Fact]
    public void A_pattern_that_runs_out_of_time_counts_as_no_match()
    {
        // The pattern backtracks exponentially on this input. The timeout turns that into "no match", so the keyword fails.
        JsonSchemaSet set = Set("{\"pattern\": \"^(a+)+$\"}");

        EvaluationResult result = Evaluate(set, "\"" + new string('a', 40) + "!\"");

        Assert.False(result.IsValid);
    }

    [Fact]
    public void A_ref_overrides_its_siblings_in_draft7()
    {
        JsonSchemaSet set = Set("{\"definitions\": {\"s\": {\"type\": \"string\"}}, \"$ref\": \"#/definitions/s\", \"minLength\": 10}");

        Assert.True(Evaluate(set, "\"a\"").IsValid);
    }

    [Fact]
    public void A_multipleOf_too_large_to_check_passes_without_an_error()
    {
        // 1e10000 is far beyond the exponent gap that the check handles exactly, so the warning is a later task and no error is reported.
        JsonSchemaSet set = Set("{\"multipleOf\": 1e-10000}");

        Assert.True(Evaluate(set, "1e10000").IsValid);
    }
}
