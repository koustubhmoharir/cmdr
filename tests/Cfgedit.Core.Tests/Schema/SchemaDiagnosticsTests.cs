using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// Severity, warnings and the keyword names of the diagnostics: a format that is only annotated is a warning and the instance stays valid, a
/// format-assertion vocabulary makes it an error, a pattern that cannot be translated is a schema warning that skips the keyword, a
/// <c>$schema</c> that no source has is a warning, and <c>multipleOf</c> too large to check is a warning.
/// </summary>
public sealed class SchemaDiagnosticsTests
{
    private const string RootUri = "http://cfgedit.invalid/schema.json";
    private const string AssertingMetaUri = "http://cfgedit.invalid/meta/assert.json";
    private const string AnnotatingMetaUri = "http://cfgedit.invalid/meta/annotate.json";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static JsonSchemaSet Set(
        string schema,
        SchemaDialect defaultDialect = SchemaDialect.Draft7,
        IReadOnlyDictionary<string, string>? extra = null)
    {
        var documents = new Dictionary<string, string> { [RootUri] = schema };
        var sources = new List<ISchemaSource> { new MapSchemaSource(documents) };
        if (extra is not null)
        {
            sources.Add(new MapSchemaSource(extra));
        }

        sources.Add(new EmbeddedSchemaSource());
        return JsonSchemaSet.Load(new Uri(RootUri), new SchemaResolver(sources), defaultDialect);
    }

    private static Instance Value(string json) => InstanceView.FromDocument(ModelTestSupport.Parse(json, StrictJson))!;

    private static EvaluationResult Evaluate(JsonSchemaSet set, string json) => JsonSchemaEvaluator.Evaluate(set, Value(json));

    // A 2020-12 meta-schema that lists format-assertion with the given boolean, and the core and applicator vocabularies.
    private static IReadOnlyDictionary<string, string> Meta(string uri, string formatAssertion) => new Dictionary<string, string>
    {
        [uri] = "{\"$id\": \"" + uri + "\", \"$schema\": \"https://json-schema.org/draft/2020-12/schema\", \"$vocabulary\": {"
            + "\"https://json-schema.org/draft/2020-12/vocab/core\": true,"
            + "\"https://json-schema.org/draft/2020-12/vocab/format-assertion\": " + formatAssertion + "},"
            + "\"$dynamicAnchor\": \"meta\", \"allOf\": [{\"$ref\": \"https://json-schema.org/draft/2020-12/meta/core\"}]}",
    };

    // ----- Severity -----

    [Fact]
    public void A_format_failure_is_a_warning_and_the_instance_stays_valid()
    {
        JsonSchemaSet set = Set("{\"format\": \"email\"}");

        EvaluationResult result = Evaluate(set, "\"not an email\"");

        Assert.True(result.IsValid);
        SchemaError warning = Assert.Single(result.Errors);
        Assert.Equal(SchemaSeverity.Warning, warning.Severity);
        Assert.Equal("format", warning.Keyword);
        Assert.Equal("email", warning.Detail.Format);
        Assert.Equal("", warning.InstanceLocation);
        Assert.Equal("/format", warning.KeywordLocation);
        Assert.EndsWith("#/format", warning.AbsoluteKeywordLocation.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public void A_format_that_passes_and_a_non_string_value_report_nothing()
    {
        JsonSchemaSet set = Set("{\"format\": \"email\"}");

        Assert.Empty(Evaluate(set, "\"joe@example.com\"").Errors);
        Assert.Empty(Evaluate(set, "12").Errors);
    }

    [Fact]
    public void A_format_cfgedit_does_not_check_reports_nothing()
    {
        JsonSchemaSet set = Set("{\"format\": \"iri\"}");

        Assert.Empty(Evaluate(set, "\"not an iri ::\"").Errors);
    }

    [Fact]
    public void A_format_that_is_not_a_string_is_a_compile_error()
    {
        JsonSchemaSet set = Set("{\"format\": 3}");

        CfgeditException error = Assert.Throws<CfgeditException>(() => Evaluate(set, "\"x\""));

        Assert.StartsWith("format must be a string", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Under_format_assertion_the_same_failure_is_an_error()
    {
        JsonSchemaSet set = Set(
            "{\"$schema\": \"" + AssertingMetaUri + "\", \"format\": \"email\"}",
            SchemaDialect.Draft202012,
            Meta(AssertingMetaUri, "true"));

        EvaluationResult result = Evaluate(set, "\"not an email\"");

        Assert.False(result.IsValid);
        Assert.Equal(SchemaSeverity.Error, Assert.Single(result.Errors).Severity);
    }

    [Fact]
    public void A_format_assertion_listed_with_false_still_asserts()
    {
        // The suite's format-assertion-false meta-schema: the boolean does not switch the vocabulary off for an implementation that knows it.
        JsonSchemaSet set = Set(
            "{\"$schema\": \"" + AssertingMetaUri + "\", \"format\": \"ipv4\"}",
            SchemaDialect.Draft202012,
            Meta(AssertingMetaUri, "false"));

        Assert.False(Evaluate(set, "\"not-an-ipv4\"").IsValid);
    }

    [Fact]
    public void A_built_in_2020_12_schema_annotates_formats_so_they_are_warnings()
    {
        JsonSchemaSet set = Set("{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\", \"format\": \"ipv4\"}");

        EvaluationResult result = Evaluate(set, "\"nope\"");

        Assert.True(result.IsValid);
        Assert.Equal(SchemaSeverity.Warning, Assert.Single(result.Errors).Severity);
    }

    [Fact]
    public void A_meta_schema_that_lists_only_format_annotation_leaves_formats_as_warnings()
    {
        var remotes = new Dictionary<string, string>
        {
            [AnnotatingMetaUri] = "{\"$id\": \"" + AnnotatingMetaUri + "\", \"$schema\": \"https://json-schema.org/draft/2020-12/schema\", "
                + "\"$vocabulary\": {\"https://json-schema.org/draft/2020-12/vocab/core\": true, "
                + "\"https://json-schema.org/draft/2020-12/vocab/format-annotation\": true}, "
                + "\"$dynamicAnchor\": \"meta\", \"allOf\": [{\"$ref\": \"https://json-schema.org/draft/2020-12/meta/core\"}]}",
        };
        JsonSchemaSet set = Set(
            "{\"$schema\": \"" + AnnotatingMetaUri + "\", \"format\": \"ipv4\"}",
            SchemaDialect.Draft202012,
            remotes);

        EvaluationResult result = Evaluate(set, "\"nope\"");

        Assert.True(result.IsValid);
        Assert.Equal(SchemaSeverity.Warning, Assert.Single(result.Errors).Severity);
    }

    [Fact]
    public void An_error_and_a_warning_together_make_the_result_invalid_and_both_are_listed()
    {
        JsonSchemaSet set = Set("{\"format\": \"ipv4\", \"type\": \"object\"}");

        EvaluationResult result = Evaluate(set, "\"nope\"");

        Assert.False(result.IsValid);
        Assert.Equal(["type", "format"], result.Errors.Select(error => error.Keyword).ToArray());
        Assert.Equal([SchemaSeverity.Error, SchemaSeverity.Warning], result.Errors.Select(error => error.Severity).ToArray());
    }

    [Fact]
    public void A_warning_inside_a_passing_anyOf_branch_is_kept()
    {
        JsonSchemaSet set = Set("{\"anyOf\": [{\"format\": \"email\"}, {\"type\": \"null\"}]}");

        EvaluationResult result = Evaluate(set, "\"not an email\"");

        Assert.True(result.IsValid);
        Assert.Equal("format", Assert.Single(result.Errors).Keyword);
    }

    [Fact]
    public void A_warning_inside_the_one_passing_oneOf_branch_is_kept()
    {
        JsonSchemaSet set = Set("{\"oneOf\": [{\"format\": \"ipv4\"}, {\"type\": \"number\"}]}");

        EvaluationResult result = Evaluate(set, "\"nope\"");

        Assert.True(result.IsValid);
        SchemaError warning = Assert.Single(result.Errors);
        Assert.Equal(SchemaSeverity.Warning, warning.Severity);
    }

    // ----- multipleOf -----

    [Fact]
    public void A_multipleOf_too_large_to_check_is_a_warning_with_the_divisor()
    {
        JsonSchemaSet set = Set("{\"multipleOf\": 1e-10000}");

        EvaluationResult result = Evaluate(set, "1e10000");

        Assert.True(result.IsValid);
        SchemaError warning = Assert.Single(result.Errors);
        Assert.Equal(SchemaSeverity.Warning, warning.Severity);
        Assert.Equal("multipleOf", warning.Keyword);
        Assert.Equal(Value("1e-10000").NumberText, warning.Detail.Limit);
    }

    [Fact]
    public void A_multipleOf_that_is_checked_exactly_and_fails_is_still_an_error()
    {
        JsonSchemaSet set = Set("{\"multipleOf\": 0.5}");

        EvaluationResult result = Evaluate(set, "1.2");

        Assert.False(result.IsValid);
        Assert.Equal(SchemaSeverity.Error, Assert.Single(result.Errors).Severity);
    }

    // ----- contains bounds -----

    [Fact]
    public void Too_many_matches_is_reported_under_maxContains()
    {
        JsonSchemaSet set = Set("{\"contains\": {\"const\": 1}, \"maxContains\": 1}", SchemaDialect.Draft202012);

        EvaluationResult result = Evaluate(set, "[1, 1]");

        Assert.False(result.IsValid);
        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("maxContains", error.Keyword);
        Assert.Equal("/maxContains", error.KeywordLocation);
        Assert.EndsWith("#/maxContains", error.AbsoluteKeywordLocation.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public void Too_few_matches_is_reported_under_minContains_when_the_schema_has_one()
    {
        JsonSchemaSet set = Set("{\"contains\": {\"const\": 1}, \"minContains\": 2}", SchemaDialect.Draft202012);

        SchemaError error = Assert.Single(Evaluate(set, "[1]").Errors);

        Assert.Equal("minContains", error.Keyword);
        Assert.Equal("/minContains", error.KeywordLocation);
    }

    [Fact]
    public void Too_few_matches_without_minContains_is_still_reported_under_contains()
    {
        JsonSchemaSet set = Set("{\"contains\": {\"const\": 1}}", SchemaDialect.Draft202012);

        Assert.Equal("contains", Assert.Single(Evaluate(set, "[2]").Errors).Keyword);
    }

    [Fact]
    public void Zero_minContains_lets_an_array_with_no_match_pass()
    {
        JsonSchemaSet set = Set("{\"contains\": {\"const\": 1}, \"minContains\": 0}", SchemaDialect.Draft202012);

        Assert.True(Evaluate(set, "[2]").IsValid);
    }

    // ----- Schema warnings -----

    [Fact]
    public void An_unknown_meta_schema_is_a_warning_at_the_keyword_and_the_inherited_dialect_is_used()
    {
        JsonSchemaSet set = Set("{\"$schema\": \"http://example.invalid/unknown.json\", \"type\": \"string\"}", SchemaDialect.Draft202012);

        SchemaWarning warning = Assert.Single(set.Warnings);

        Assert.Contains("\"http://example.invalid/unknown.json\" names no meta-schema", warning.Message, StringComparison.Ordinal);
        Assert.Equal(1, warning.Line);
        Assert.Equal(2, warning.Column);
        Assert.Equal(SchemaDialect.Draft202012, set.Dialect);
        Assert.False(Evaluate(set, "3").IsValid);
    }

    [Fact]
    public void A_known_meta_schema_is_not_a_warning()
    {
        JsonSchemaSet set = Set("{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\"}");

        Assert.Empty(set.Warnings);
    }

    [Fact]
    public void A_pattern_that_cannot_be_translated_is_a_warning_when_its_place_is_compiled_and_the_keyword_is_skipped()
    {
        JsonSchemaSet set = Set("{\"pattern\": \"\\\\p{Script=Greek}\"}");

        Assert.Empty(set.Warnings);

        EvaluationResult result = Evaluate(set, "\"anything\"");

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        SchemaWarning warning = Assert.Single(set.Warnings);
        Assert.Contains("cannot be translated to .NET", warning.Message, StringComparison.Ordinal);
        Assert.Equal(1, warning.Line);
        Assert.Equal(2, warning.Column);
    }

    [Fact]
    public void An_untranslatable_patternProperties_pattern_skips_it_and_additionalProperties_too()
    {
        JsonSchemaSet set = Set("{\"patternProperties\": {\"\\\\p{Alphabetic}\": {\"type\": \"string\"}}, \"additionalProperties\": false}");

        EvaluationResult result = Evaluate(set, "{\"x\": 1}");

        Assert.True(result.IsValid);
        Assert.Equal(2, set.Warnings.Count);
        Assert.Contains(set.Warnings, warning => warning.Message.StartsWith("patternProperties ", StringComparison.Ordinal));
        Assert.Contains(set.Warnings, warning => warning.Message.StartsWith("additionalProperties ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_warning_is_listed_once_however_often_its_place_is_reached()
    {
        JsonSchemaSet set = Set("{\"items\": {\"pattern\": \"\\\\p{Alphabetic}\"}}");

        Evaluate(set, "[\"a\"]");
        Evaluate(set, "[\"b\", \"c\"]");

        Assert.Single(set.Warnings);
    }

    [Fact]
    public void An_invalid_pattern_is_still_a_compile_error_not_a_warning()
    {
        JsonSchemaSet set = Set("{\"pattern\": \"a)\"}");

        Assert.Throws<CfgeditException>(() => Evaluate(set, "\"a\""));
        Assert.Empty(set.Warnings);
    }
}
