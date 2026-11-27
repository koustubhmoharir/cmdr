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

    // ----- Diagnostics: placement, best branch, duplicate keys, errorMessage, deprecation, ordering -----

    private static IReadOnlyList<SchemaDiagnostic> Diagnostics(string schema, string json, SchemaDialect dialect = SchemaDialect.Draft7)
    {
        JsonSchemaSet set = Set(schema, dialect);
        Instance root = Value(json);
        return SchemaDiagnostics.From(JsonSchemaEvaluator.Evaluate(set, root), root);
    }

    private static NodePath NodeAt(params PathStep[] steps) => new(steps);

    private static readonly NodePath DocumentRoot = NodeAt(new ItemStep(0));

    // ----- Best branch -----

    [Fact]
    public void A_failed_oneOf_reports_the_best_branch_enum_with_a_suggestion_not_matches_none()
    {
        const string schema = "{\"oneOf\": ["
            + "{\"title\": \"Command\", \"required\": [\"program\"], \"properties\": {\"program\": {\"type\": \"string\"}, \"stdin\": {\"enum\": [\"pipe\", \"inherit\"]}}},"
            + "{\"title\": \"Group\", \"required\": [\"items\"], \"properties\": {\"items\": {\"type\": \"array\"}}}]}";

        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(schema, "{\"program\": \"x\", \"stdin\": \"pip\"}"));

        Assert.Equal("\"pip\" is not one of pipe, inherit; did you mean pipe?", diagnostic.Message);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("stdin", 0)), diagnostic.Node);
        Assert.Equal(PartKind.Value, diagnostic.Part);
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal("/stdin", diagnostic.InstanceLocation);
        Assert.Equal("/oneOf/0/properties/stdin/enum", diagnostic.KeywordLocation);
    }

    [Fact]
    public void A_const_discriminator_that_did_not_match_loses_to_the_branch_whose_discriminator_matched()
    {
        // Branch 0 fails on its const at kind (one level down, which the depth rule alone would prefer). Branch 1 matches its const and
        // fails on required. The discriminator that matched wins, so the message is about the missing names.
        const string schema = "{\"oneOf\": ["
            + "{\"properties\": {\"kind\": {\"const\": \"a\"}}},"
            + "{\"properties\": {\"kind\": {\"const\": \"b\"}}, \"required\": [\"x\", \"y\"]}]}";

        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(schema, "{\"kind\": \"b\"}"));

        Assert.Equal("missing required properties x, y", diagnostic.Message);
        Assert.Equal(DocumentRoot, diagnostic.Node);
        Assert.Null(diagnostic.Part);
        Assert.Equal("/oneOf/1/required", diagnostic.KeywordLocation);
    }

    [Fact]
    public void When_every_branch_fails_only_on_type_one_diagnostic_merges_the_types()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics("{\"anyOf\": [{\"type\": \"string\"}, {\"type\": \"object\"}]}", "3"));

        Assert.Equal("expected string or object, found number 3", diagnostic.Message);
        Assert.Equal(PartKind.Value, diagnostic.Part);
        Assert.Equal("/anyOf/0/type", diagnostic.KeywordLocation);
    }

    [Fact]
    public void A_oneOf_with_two_passing_branches_is_one_diagnostic_naming_them_by_number_from_one_without_titles()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics("{\"oneOf\": [{\"type\": \"number\"}, {\"minimum\": 0}]}", "5"));

        Assert.Equal("matches more than one of: branch 1, branch 2", diagnostic.Message);
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal("/oneOf", diagnostic.KeywordLocation);
    }

    [Fact]
    public void A_oneOf_with_two_passing_titled_branches_names_them_by_title()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"oneOf\": [{\"title\": \"Command\", \"type\": \"number\"}, {\"title\": \"Group\", \"minimum\": 0}]}",
            "5"));

        Assert.Equal("matches more than one of: Command, Group", diagnostic.Message);
    }

    [Fact]
    public void A_oneOf_names_by_number_when_one_matched_branch_has_no_title()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"oneOf\": [{\"title\": \"Command\", \"type\": \"number\"}, {\"minimum\": 0}]}",
            "5"));

        Assert.Equal("matches more than one of: branch 1, branch 2", diagnostic.Message);
    }

    [Fact]
    public void A_single_value_enum_is_a_discriminator_so_its_branch_loses()
    {
        // An enum with one value is a const in disguise: branch 0's mismatch on it is a discriminator that did not match.
        const string schema = "{\"oneOf\": ["
            + "{\"properties\": {\"kind\": {\"enum\": [\"a\"]}}},"
            + "{\"properties\": {\"kind\": {\"const\": \"b\"}}, \"required\": [\"x\", \"y\"]}]}";

        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(schema, "{\"kind\": \"b\"}"));

        Assert.Equal("missing required properties x, y", diagnostic.Message);
    }

    [Fact]
    public void The_best_branch_is_chosen_recursively_when_it_contains_a_failed_anyOf()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"oneOf\": [{\"anyOf\": [{\"type\": \"string\"}, {\"type\": \"boolean\"}]}, {\"type\": \"object\"}]}",
            "3"));

        Assert.Equal("expected string or boolean, found number 3", diagnostic.Message);
        Assert.Equal("/oneOf/0/anyOf/0/type", diagnostic.KeywordLocation);
    }

    // ----- Placement -----

    [Fact]
    public void Scalar_errors_sit_on_the_value_part_of_their_node_through_arrays_and_members()
    {
        const string schema = "{\"type\": \"object\", \"properties\": {"
            + "\"servers\": {\"type\": \"array\", \"items\": {\"type\": \"object\", \"properties\": {\"port\": {\"maximum\": 65535}}}},"
            + "\"mode\": {\"enum\": [\"parallel\", \"sequence\"]}}}";

        IReadOnlyList<SchemaDiagnostic> diagnostics = Diagnostics(schema, "{\"servers\": [{\"port\": 70000, \"name\": \"x\"}], \"mode\": \"paralel\"}");

        Assert.Equal(2, diagnostics.Count);
        SchemaDiagnostic port = diagnostics[0];
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("servers", 0), new ItemStep(0), new MemberStep("port", 0)), port.Node);
        Assert.Equal(PartKind.Value, port.Part);
        Assert.Equal("70000 is above the maximum 65535", port.Message);
        Assert.Equal("/servers/0/port", port.InstanceLocation);
        Assert.Equal("/properties/servers/items/properties/port/maximum", port.KeywordLocation);

        SchemaDiagnostic mode = diagnostics[1];
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("mode", 0)), mode.Node);
        Assert.Equal(PartKind.Value, mode.Part);
        Assert.Equal("\"paralel\" is not one of parallel, sequence; did you mean parallel?", mode.Message);
    }

    [Fact]
    public void A_disallowed_member_is_placed_on_its_own_key_once_per_name()
    {
        IReadOnlyList<SchemaDiagnostic> diagnostics = Diagnostics(
            "{\"properties\": {\"a\": {}}, \"additionalProperties\": false}",
            "{\"a\": 1, \"x\": 2, \"y\": 3}");

        Assert.Equal(2, diagnostics.Count);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("x", 0)), diagnostics[0].Node);
        Assert.Equal(PartKind.Key, diagnostics[0].Part);
        Assert.Equal("property x is not allowed", diagnostics[0].Message);
        Assert.Equal("/x", diagnostics[0].InstanceLocation);
        Assert.Equal("/additionalProperties", diagnostics[0].KeywordLocation);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("y", 0)), diagnostics[1].Node);
        Assert.Equal("property y is not allowed", diagnostics[1].Message);
    }

    [Fact]
    public void A_repeated_disallowed_key_is_placed_on_its_last_member_as_validation_reads_it()
    {
        // The repeated key is also a duplicate-key warning on the same member, so the error is picked out by severity.
        IReadOnlyList<SchemaDiagnostic> diagnostics = Diagnostics("{\"additionalProperties\": false}", "{\"x\": 1, \"x\": 2}");
        SchemaDiagnostic diagnostic = Assert.Single(diagnostics, item => item.Severity == SchemaSeverity.Error);

        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("x", 1)), diagnostic.Node);
        Assert.Equal(PartKind.Key, diagnostic.Part);
        Assert.Equal("property x is not allowed", diagnostic.Message);
    }

    [Fact]
    public void A_propertyNames_failure_is_placed_on_the_name_it_is_about()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics("{\"propertyNames\": {\"pattern\": \"^[a-z]+$\"}}", "{\"Ab\": 1}"));

        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("Ab", 0)), diagnostic.Node);
        Assert.Equal(PartKind.Key, diagnostic.Part);
        Assert.Equal("\"Ab\" does not match the pattern ^[a-z]+$", diagnostic.Message);
        Assert.Equal("/Ab", diagnostic.InstanceLocation);
        Assert.Equal("/propertyNames/pattern", diagnostic.KeywordLocation);
    }

    [Fact]
    public void A_failure_through_a_ref_is_placed_on_the_referring_value_with_the_ref_in_its_keyword_location()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"$defs\": {\"n\": {\"minimum\": 5}}, \"properties\": {\"a\": {\"$ref\": \"#/$defs/n\"}}}",
            "{\"a\": 1}"));

        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("a", 0)), diagnostic.Node);
        Assert.Equal(PartKind.Value, diagnostic.Part);
        Assert.Equal("1 is below the minimum 5", diagnostic.Message);
        Assert.Equal("/a", diagnostic.InstanceLocation);
        Assert.Equal("/properties/a/$ref/minimum", diagnostic.KeywordLocation);
    }

    [Fact]
    public void A_failed_then_is_reported_under_then()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics("{\"if\": {\"const\": 1}, \"then\": {\"minimum\": 5}}", "1"));

        Assert.Equal("1 is below the minimum 5", diagnostic.Message);
        Assert.Equal("/then/minimum", diagnostic.KeywordLocation);
    }

    // ----- Duplicate keys -----

    [Fact]
    public void A_repeated_key_is_a_warning_on_the_later_key()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics("{}", "{\"a\": 1, \"a\": 2}"));

        Assert.Equal(SchemaSeverity.Warning, diagnostic.Severity);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("a", 1)), diagnostic.Node);
        Assert.Equal(PartKind.Key, diagnostic.Part);
        Assert.Equal("duplicate key; most readers use the last one", diagnostic.Message);
        Assert.Equal("/a", diagnostic.InstanceLocation);
        Assert.Equal(string.Empty, diagnostic.KeywordLocation);
    }

    // ----- errorMessage -----

    [Fact]
    public void errorMessage_replaces_only_the_errors_of_its_own_keywords()
    {
        IReadOnlyList<SchemaDiagnostic> diagnostics = Diagnostics(
            "{\"properties\": {\"a\": {\"type\": \"string\", \"errorMessage\": \"a must be text\"}, \"b\": {\"type\": \"string\"}}}",
            "{\"a\": 1, \"b\": 2}");

        Assert.Equal(["a must be text", "expected string, found number 2"], diagnostics.Select(item => item.Message).ToArray());
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("a", 0)), diagnostics[0].Node);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("b", 0)), diagnostics[1].Node);
    }

    [Fact]
    public void errorMessage_does_not_replace_the_errors_of_a_subschema_below_it()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"properties\": {\"a\": {\"errorMessage\": \"a is wrong\", \"properties\": {\"b\": {\"type\": \"string\"}}}}}",
            "{\"a\": {\"b\": 1}}"));

        Assert.Equal("expected string, found number 1", diagnostic.Message);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("a", 0), new MemberStep("b", 0)), diagnostic.Node);
    }

    // ----- Deprecation -----

    [Fact]
    public void deprecated_in_2020_12_is_a_warning_on_the_value_wherever_the_subschema_applies()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"$schema\": \"https://json-schema.org/draft/2020-12/schema\", \"properties\": {\"old\": {\"deprecated\": true}}}",
            "{\"old\": 1}"));

        Assert.Equal(SchemaSeverity.Warning, diagnostic.Severity);
        Assert.Equal("deprecated", diagnostic.Message);
        Assert.Equal(NodeAt(new ItemStep(0), new MemberStep("old", 0)), diagnostic.Node);
        Assert.Equal(PartKind.Value, diagnostic.Part);
        Assert.Equal("/properties/old/deprecated", diagnostic.KeywordLocation);
    }

    [Fact]
    public void deprecationMessage_in_draft_07_is_a_warning_with_the_message()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"properties\": {\"old\": {\"deprecationMessage\": \"use new\"}}}",
            "{\"old\": 1}"));

        Assert.Equal("deprecated: use new", diagnostic.Message);
        Assert.Equal(SchemaSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void deprecated_inside_a_failed_branch_vanishes_with_it()
    {
        // Both branches fail on type. The merged type error stays, and the warning of the first branch does not come with it.
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"anyOf\": [{\"deprecationMessage\": \"old\", \"type\": \"string\"}, {\"type\": \"boolean\"}]}",
            "1"));

        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal("expected string or boolean, found number 1", diagnostic.Message);
    }

    [Fact]
    public void deprecated_inside_a_passing_branch_is_kept()
    {
        SchemaDiagnostic diagnostic = Assert.Single(Diagnostics(
            "{\"anyOf\": [{\"deprecationMessage\": \"old\", \"type\": \"string\"}, {\"type\": \"number\"}]}",
            "\"x\""));

        Assert.Equal(SchemaSeverity.Warning, diagnostic.Severity);
        Assert.Equal("deprecated: old", diagnostic.Message);
        Assert.Equal("/anyOf/0/deprecationMessage", diagnostic.KeywordLocation);
    }

    // ----- Ordering and robustness -----

    [Fact]
    public void At_one_place_errors_come_before_warnings()
    {
        IReadOnlyList<SchemaDiagnostic> diagnostics = Diagnostics("{\"type\": \"integer\", \"format\": \"date\"}", "\"2026-13-01\"");

        Assert.Equal(["expected integer, found string \"2026-13-01\"", "\"2026-13-01\" is not a valid date"], diagnostics.Select(item => item.Message).ToArray());
        Assert.Equal([SchemaSeverity.Error, SchemaSeverity.Warning], diagnostics.Select(item => item.Severity).ToArray());
    }

    [Fact]
    public void Diagnostics_are_in_document_order_by_the_start_of_their_place()
    {
        // The later member's error is listed second even though the schema checks it first.
        IReadOnlyList<SchemaDiagnostic> diagnostics = Diagnostics(
            "{\"properties\": {\"z\": {\"type\": \"string\"}, \"a\": {\"type\": \"string\"}}}",
            "{\"a\": 1, \"z\": 2}");

        Assert.Equal(["/a", "/z"], diagnostics.Select(item => item.InstanceLocation).ToArray());
    }

    [Fact]
    public void A_result_with_an_unexpected_shape_reads_as_fails_and_does_not_throw()
    {
        var unknown = new SchemaError(Instance.CreateNumber("1"), string.Empty, "/frobnicate", new Uri("http://cfgedit.invalid/x#/frobnicate"),
            "frobnicate", SchemaErrorDetail.None);
        var anyOfWithoutBranches = new SchemaError(Instance.CreateNumber("1"), string.Empty, "/anyOf", new Uri("http://cfgedit.invalid/x#/anyOf"),
            "anyOf", SchemaErrorDetail.None);
        var result = new EvaluationResult(false, [unknown, anyOfWithoutBranches]);

        IReadOnlyList<SchemaDiagnostic> diagnostics = SchemaDiagnostics.From(result, Instance.CreateNumber("1"));

        Assert.Equal(["fails anyOf", "fails frobnicate"], diagnostics.Select(item => item.Message).OrderBy(text => text, StringComparer.Ordinal).ToArray());
    }
}
