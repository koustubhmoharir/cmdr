using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The message of each keyword. The expected texts are written out by hand, and each row runs the real evaluator on a schema and an
/// instance, then reads the message of the error it raised. Nothing here computes an expected text with <see cref="SchemaMessages"/>.
/// </summary>
public sealed class SchemaMessagesTests
{
    private const string RootUri = "http://cfgedit.invalid/schema.json";
    private const string Draft4 = "\"$schema\": \"http://json-schema.org/draft-04/schema#\"";
    private const string Draft2019 = "\"$schema\": \"https://json-schema.org/draft/2019-09/schema\"";
    private const string Draft2020 = "\"$schema\": \"https://json-schema.org/draft/2020-12/schema\"";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static JsonSchemaSet Set(string schema)
    {
        var documents = new Dictionary<string, string> { [RootUri] = schema };
        var sources = new List<ISchemaSource> { new MapSchemaSource(documents), new EmbeddedSchemaSource() };
        return JsonSchemaSet.Load(new Uri(RootUri), new SchemaResolver(sources), SchemaDialect.Draft7);
    }

    private static Instance Value(string json) => InstanceView.FromDocument(ModelTestSupport.Parse(json, StrictJson))!;

    // The messages of every error the evaluator raised, in order.
    private static string[] Messages(string schema, string json)
    {
        JsonSchemaSet set = Set(schema);
        EvaluationResult result = JsonSchemaEvaluator.Evaluate(set, Value(json));
        return result.Errors.Select(SchemaMessages.Text).ToArray();
    }

    /// <summary>Every row: the schema, the instance, and the exact message of the one error it raises.</summary>
    public static IEnumerable<object[]> Rows()
    {
        // type. The found value is the instance's own text, a number as written.
        yield return [@"{""type"": ""integer""}", @"""8080""", @"expected integer, found string ""8080"""];
        yield return [@"{""type"": [""string"", ""object""]}", "3", "expected string or object, found number 3"];
        yield return [@"{""type"": [""string"", ""number"", ""boolean""]}", "null", "expected string, number, boolean, found null"];
        yield return [@"{""type"": ""string""}", "true", "expected string, found boolean true"];
        yield return [@"{""type"": ""string""}", "{}", "expected string, found an object"];
        yield return [@"{""type"": ""string""}", "[]", "expected string, found an array"];
        yield return [@"{""type"": ""integer""}", "1.50", "expected integer, found number 1.50"];
        yield return [@"{""type"": ""string""}", "null", "expected string, found null"];

        // enum: strings in the list are plain, the value is JSON, the suggestion is within two edits and strictly closest.
        yield return [@"{""enum"": [""parallel"", ""sequence""]}", @"""paralel""", @"""paralel"" is not one of parallel, sequence; did you mean parallel?"];
        yield return [@"{""enum"": [""a"", ""b""]}", @"""zzzzz""", @"""zzzzz"" is not one of a, b"];
        yield return [@"{""enum"": [""abc"", ""abd""]}", @"""abx""", @"""abx"" is not one of abc, abd"];
        yield return [@"{""enum"": [1, 2]}", "3", "3 is not one of 1, 2"];
        yield return [@"{""enum"": [1.50]}", "2", "2 is not one of 1.50"];
        yield return [@"{""enum"": [""1""]}", "1", "1 is not one of 1"];
        yield return [@"{""enum"": [""a"", ""b"", ""c"", ""d"", ""e"", ""f"", ""g"", ""h"", ""i"", ""j""]}", @"""zzzzz""",
            @"""zzzzz"" is not one of a, b, c, d, e, f, g, h, … (2 more)"];

        // const
        yield return [@"{""const"": ""v2""}", @"""v1""", @"must be ""v2"""];
        yield return [@"{""const"": 1.50}", "2", "must be 1.50"];

        // required
        yield return [@"{""required"": [""program""]}", "{}", "missing required property program"];
        yield return [@"{""required"": [""a"", ""b""]}", "{}", "missing required properties a, b"];

        // additionalProperties: false names the one disallowed property.
        yield return [@"{""additionalProperties"": false, ""properties"": {""a"": {}}}", @"{""a"": 1, ""foo"": 2}", "property foo is not allowed"];
        yield return [@"{""additionalProperties"": false}", @"{""x"": 1, ""y"": 2}", "properties x, y are not allowed"];

        // numeric bounds: the limit is JsonNumber text, the value is its own text when plain.
        yield return [@"{""minimum"": 10}", "9", "9 is below the minimum 10"];
        yield return [@"{""maximum"": 65535}", "70000", "70000 is above the maximum 65535"];
        yield return [@"{""minimum"": 1.50}", "1", "1 is below the minimum 1.5"];
        yield return [@"{""maximum"": 10}", "1.50e1", "1.50e1 is above the maximum 10"];
        yield return [@"{""exclusiveMinimum"": 0}", "0", "0 must be above 0"];
        yield return [@"{""exclusiveMaximum"": 10}", "10", "10 must be below 10"];

        // draft-04 boolean exclusive bounds read as the exclusive wording; the non-exclusive one does not.
        yield return ["{" + Draft4 + ", \"maximum\": 10, \"exclusiveMaximum\": true}", "10", "10 must be below 10"];
        yield return ["{" + Draft4 + ", \"minimum\": 0, \"exclusiveMinimum\": true}", "0", "0 must be above 0"];
        yield return ["{" + Draft4 + ", \"maximum\": 10, \"exclusiveMaximum\": false}", "11", "11 is above the maximum 10"];

        // lengths and counts. The singular is used for a limit or count of one.
        yield return [@"{""minLength"": 3}", @"""ab""", @"""ab"" is shorter than 3 characters"];
        yield return [@"{""minLength"": 1}", @"""""", "\"\" is shorter than 1 character"];
        yield return [@"{""maxLength"": 2}", @"""abc""", @"""abc"" is longer than 2 characters"];
        yield return [@"{""minItems"": 2}", "[1]", "has 1 item, fewer than the minimum 2"];
        yield return [@"{""maxItems"": 4}", "[1, 2, 3, 4, 5]", "has 5 items, more than the maximum 4"];
        yield return [@"{""minProperties"": 2}", @"{""a"": 1}", "has 1 property, fewer than the minimum 2"];
        yield return [@"{""maxProperties"": 1}", @"{""a"": 1, ""b"": 2}", "has 2 properties, more than the maximum 1"];

        // pattern, format, multipleOf
        yield return [@"{""pattern"": ""^\\S+$""}", @"""a b""", @"""a b"" does not match the pattern ^\S+$"];
        yield return [@"{""pattern"": ""^[\\u0041]+$""}", @"""b""", @"""b"" does not match the pattern ^[A]+$"];
        yield return ["{\"pattern\": \"^[^\\\\u0000]+$\"}", "\"\"", "\"\" does not match the pattern ^[^\\0]+$"];
        yield return [@"{""format"": ""date""}", @"""2026-13-01""", @"""2026-13-01"" is not a valid date"];
        yield return [@"{""format"": ""email""}", @"""nope""", @"""nope"" is not a valid email address"];
        yield return [@"{""multipleOf"": 0.5}", "1.2", "1.2 is not a multiple of 0.5"];
        yield return [@"{""multipleOf"": 0.1}", "1e20000", "1e20000 is too large to check against multipleOf 0.1"];

        // false, additionalItems (the tuple length is the limit), uniqueItems (the two equal indexes), dependencies
        yield return ["false", "1", "no value is allowed here"];
        yield return [@"{""items"": [{}], ""additionalItems"": false}", "[1, 2, 3]", "has 3 items, more than the 1 that items allows"];
        yield return [@"{""uniqueItems"": true}", "[1, 2, 3, 4, 5, 2]", "items 1 and 5 are equal"];
        yield return [@"{""dependencies"": {""a"": [""b""]}}", @"{""a"": 1}", "property a requires b"];
        yield return ["{" + Draft2019 + ", \"dependentRequired\": {\"a\": [\"b\", \"c\"]}}", @"{""a"": 1}", "property a requires b, c"];

        // propertyNames: the message names the name
        yield return [@"{""propertyNames"": {""pattern"": ""^[a-z]+$""}}", @"{""Ab"": 1}", @"""Ab"" does not match the pattern ^[a-z]+$"];

        // contains bounds (2019-09 and later)
        yield return ["{" + Draft2020 + ", \"contains\": {\"const\": 1}}", "[2]", "no item matches the contains schema"];
        yield return ["{" + Draft2020 + ", \"contains\": {\"const\": 1}, \"minContains\": 2}", "[1]", "contains 1 matching item, fewer than the minimum 2"];
        yield return ["{" + Draft2020 + ", \"contains\": {\"const\": 1}, \"minContains\": 1}", "[2]", "contains 0 matching items, fewer than the minimum 1"];
        yield return ["{" + Draft2020 + ", \"contains\": {\"const\": 1}, \"maxContains\": 1}", "[1, 1]", "contains 2 matching items, more than the maximum 1"];
        yield return ["{" + Draft2020 + ", \"contains\": {\"const\": 1}, \"maxContains\": 2}", "[1, 1, 1]", "contains 3 matching items, more than the maximum 2"];

        // not names the keyword location, since the subschema's own text would be noise
        yield return [@"{""not"": {""type"": ""string""}}", @"""x""", "must not match the schema at /not"];

        // unevaluated keywords (2020-12)
        yield return ["{" + Draft2020 + ", \"properties\": {\"a\": {}}, \"unevaluatedProperties\": false}", @"{""a"": 1, ""b"": 2}", "property b is not allowed"];
        yield return ["{" + Draft2020 + ", \"prefixItems\": [{}], \"unevaluatedItems\": false}", "[1, 2]", "no value is allowed here"];

        // deprecation (warnings): the flag with the meta-data vocabulary, and the message on its own or with the flag
        yield return ["{" + Draft2020 + ", \"deprecated\": true}", "1", "deprecated"];
        yield return [@"{""deprecationMessage"": ""use b""}", "1", "deprecated: use b"];
        yield return ["{" + Draft2019 + ", \"deprecated\": true, \"deprecationMessage\": \"gone\"}", "1", "deprecated: gone"];

        // errorMessage replaces the generated text; the if/then failure is the then keyword's own error
        yield return [@"{""type"": ""string"", ""errorMessage"": ""must be text""}", "1", "must be text"];
        yield return [@"{""if"": {""const"": 1}, ""then"": {""minimum"": 5}}", "1", "1 is below the minimum 5"];
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Each_keyword_has_its_message(string schema, string instance, string expected)
    {
        Assert.Equal([expected], Messages(schema, instance));
    }

    [Fact]
    public void A_message_does_not_name_the_location()
    {
        // The location is in the detail line, not in the message.
        string[] messages = Messages(@"{""properties"": {""port"": {""maximum"": 65535}}}", @"{""port"": 70000}");

        Assert.Equal(["70000 is above the maximum 65535"], messages);
    }

    [Fact]
    public void A_string_at_the_cut_point_is_cut_between_graphemes_and_never_inside_a_surrogate_pair()
    {
        // 39 letters, then one emoji (one grapheme, two UTF-16 units), then 20 letters: 60 grapheme clusters.
        // The first 40 graphemes end with the emoji; the cut must keep it whole.
        string text = new string('a', 39) + "\U0001F600" + new string('b', 20);
        string json = "\"" + text + "\"";

        string[] messages = Messages("{\"maxLength\": 3}", json);

        string expectedValue = "\"" + new string('a', 39) + "\U0001F600" + "…\"";
        Assert.Equal([expectedValue + " is longer than 3 characters"], messages);
    }

    [Fact]
    public void A_string_of_exactly_forty_graphemes_is_not_cut()
    {
        string json = "\"" + new string('a', 40) + "\"";

        string[] messages = Messages("{\"maxLength\": 3}", json);

        Assert.Equal(["\"" + new string('a', 40) + "\" is longer than 3 characters"], messages);
    }

    [Fact]
    public void A_combining_sequence_at_the_cut_point_stays_with_its_base()
    {
        // "e" plus a combining acute accent is one grapheme. Thirty-nine letters then "e" + U+0301 is the 40th grapheme.
        string text = new string('a', 39) + "é" + "zzz";

        string[] messages = Messages("{\"maxLength\": 3}", "\"" + text + "\"");

        Assert.Equal(["\"" + new string('a', 39) + "é…\" is longer than 3 characters"], messages);
    }

    [Fact]
    public void A_type_list_of_two_joins_with_or_and_a_longer_one_with_commas()
    {
        Assert.Equal(["expected string or number, found boolean true"], Messages(@"{""type"": [""string"", ""number""]}", "true"));
        Assert.Equal(["expected string, number, boolean, found null"], Messages(@"{""type"": [""string"", ""number"", ""boolean""]}", "null"));
    }

    // ----- Fallbacks: a shape that no keyword message covers reads as "fails <keyword>", and never throws -----

    [Fact]
    public void An_error_with_an_unknown_keyword_reads_fails_and_the_keyword()
    {
        var error = new SchemaError(
            Instance.CreateNumber("1"),
            string.Empty,
            "/frobnicate",
            new Uri(RootUri + "#/frobnicate"),
            "frobnicate",
            SchemaErrorDetail.None);

        Assert.Equal("fails frobnicate", SchemaMessages.Text(error));
    }

    [Fact]
    public void A_type_error_without_names_and_an_anyOf_without_branches_read_as_fails()
    {
        Uri uri = new(RootUri + "#/x");
        var typeError = new SchemaError(Instance.CreateNumber("1"), string.Empty, "/type", uri, "type", SchemaErrorDetail.None);
        var anyOf = new SchemaError(Instance.CreateNumber("1"), string.Empty, "/anyOf", uri, "anyOf", SchemaErrorDetail.None);

        Assert.Equal("fails type", SchemaMessages.Text(typeError));
        Assert.Equal("fails anyOf", SchemaMessages.Text(anyOf));
    }

    [Fact]
    public void A_custom_message_wins_over_the_generated_text_and_is_used_as_is()
    {
        var error = new SchemaError(
            Instance.CreateNumber("1"),
            string.Empty,
            "/type",
            new Uri(RootUri + "#/type"),
            "type",
            new SchemaErrorDetail { Names = ["string"] },
            SchemaSeverity.Error,
            "bad value: {0}");

        Assert.Equal("bad value: {0}", SchemaMessages.Text(error));
    }
}
