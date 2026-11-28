using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;
using Shared.Core;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The application checks inside the session: they run for the chosen schema's URI on a JSON document, their problems are part of the validation
/// (the title, Update's cache, Preview), and a check that throws is one warning.
/// </summary>
public sealed class SchemaSessionChecksTests
{
    private const string CheckUri = "https://example.test/checked.schema.json";
    private const string OtherUri = "https://example.test/other.schema.json";
    private const string DocumentPath = "/cfgedit-checks-tests/checked.json";

    // "a" must be a string, so {"a": 1} has a schema error on a's value.
    private const string Schema = """
        { "type": "object", "properties": { "a": { "type": "string" }, "b": { "type": "string" } } }
        """;

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static SchemaSession Session(params IConfigCheck[] checks) =>
        new(
            new SchemaOptions(CheckUri),
            CfgeditSettings.Defaults(),
            [new MapSchemaSource(new Dictionary<string, string> { [CheckUri] = Schema, [OtherUri] = Schema })],
            checks);

    private static ConfigDocument Doc(string text = "{\"a\": \"x\", \"b\": \"y\"}") => ModelTestSupport.Parse(text, StrictJson);

    [Fact]
    public void The_check_runs_on_the_documents_text_and_path_when_its_schema_is_chosen()
    {
        var check = new FakeConfigCheck(CheckUri);
        SchemaSession session = Session(check);
        ConfigDocument document = Doc();

        session.Update(DocumentPath, document);

        Assert.Equal(1, check.Calls);
        Assert.Equal(Path.GetFullPath(DocumentPath), check.LastPath);
        Assert.Equal(document.Source.Text, check.LastText);
    }

    [Fact]
    public void A_problem_is_a_diagnostic_on_its_node_and_counts_in_the_title()
    {
        var check = new FakeConfigCheck(CheckUri) { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad", "/b")] };
        SchemaSession session = Session(check);

        SchemaValidation validation = session.Update(DocumentPath, Doc());

        SchemaDiagnostic only = Assert.Single(validation.Diagnostics);
        Assert.Equal("fake: bad", only.Message);
        Assert.Equal(SchemaSeverity.Error, only.Severity);
        Assert.NotNull(only.Node);
        Assert.Equal(PartKind.Value, only.Part);
        Assert.Equal($"schema: {session.SchemaName} ✗ 1", session.Title);
    }

    [Fact]
    public void The_title_counts_check_errors_and_warnings()
    {
        var check = new FakeConfigCheck(CheckUri)
        {
            Problems =
            [
                new ConfigCheckProblem(ConfigCheckSeverity.Error, "one", "/a"),
                new ConfigCheckProblem(ConfigCheckSeverity.Error, "two", "/b"),
                new ConfigCheckProblem(ConfigCheckSeverity.Warning, "three", null),
            ],
        };
        SchemaSession session = Session(check);

        session.Update(DocumentPath, Doc());

        Assert.Equal($"schema: {session.SchemaName} ✗ 2 ! 1", session.Title);
    }

    [Fact]
    public void The_check_runs_once_for_the_same_document_instance()
    {
        var check = new FakeConfigCheck(CheckUri);
        SchemaSession session = Session(check);
        ConfigDocument document = Doc();

        SchemaValidation first = session.Update(DocumentPath, document);
        SchemaValidation second = session.Update(DocumentPath, document);

        Assert.Equal(1, check.Calls);
        Assert.Same(first, second);
    }

    [Fact]
    public void Preview_includes_the_check_problems_and_leaves_the_cached_update_alone()
    {
        var check = new FakeConfigCheck(CheckUri) { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad", "/a")] };
        SchemaSession session = Session(check);
        session.Update(DocumentPath, Doc());
        string title = session.Title;

        SchemaValidation preview = session.Preview(DocumentPath, Doc("{\"a\": \"z\"}"));

        Assert.Contains(preview.Diagnostics, item => item.Message == "fake: bad");
        Assert.Equal(2, check.Calls);
        Assert.Equal(title, session.Title);
    }

    [Fact]
    public void Update_after_Preview_returns_the_same_validation_object_for_the_same_document()
    {
        var check = new FakeConfigCheck(CheckUri) { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad", "/a")] };
        SchemaSession session = Session(check);
        ConfigDocument document = Doc();
        SchemaValidation updated = session.Update(DocumentPath, document);

        session.Preview(DocumentPath, Doc("{\"a\": \"z\"}"));
        int callsAfterPreview = check.Calls;
        SchemaValidation again = session.Update(DocumentPath, document);

        Assert.Same(updated, again);
        Assert.Equal(callsAfterPreview, check.Calls);
    }

    [Fact]
    public void A_check_for_another_schema_is_not_run()
    {
        var check = new FakeConfigCheck(OtherUri) { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad", "/a")] };
        SchemaSession session = Session(check);

        SchemaValidation validation = session.Update(DocumentPath, Doc());

        Assert.Equal(0, check.Calls);
        Assert.Empty(validation.Diagnostics);
    }

    [Theory]
    [InlineData("yaml", "a: 1\n")]
    [InlineData("toml", "a = 1\n")]
    public void A_check_is_not_run_for_a_document_that_is_not_JSON(string format, string text)
    {
        var check = new FakeConfigCheck(CheckUri) { Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad", "/a")] };
        SchemaSession session = Session(check);

        SchemaValidation validation = session.Update(DocumentPath, ModelTestSupport.Parse(text, Formats.FromName(format)!));

        Assert.Equal(CheckUri, session.SchemaUri?.AbsoluteUri);
        Assert.Equal(0, check.Calls);
        Assert.DoesNotContain(validation.Diagnostics, item => item.KeywordLocation == "check:fake");
    }

    [Fact]
    public void A_check_that_throws_is_one_warning_and_Update_does_not_throw()
    {
        var check = new FakeConfigCheck(CheckUri) { Throw = new InvalidOperationException("boom") };
        SchemaSession session = Session(check);

        SchemaValidation validation = session.Update(DocumentPath, Doc());

        SchemaDiagnostic only = Assert.Single(validation.Diagnostics);
        Assert.Null(only.Node);
        Assert.Equal(SchemaSeverity.Warning, only.Severity);
        Assert.Equal("fake check failed: boom", only.Message);
        Assert.Equal("check:fake", only.KeywordLocation);
        Assert.Equal($"schema: {session.SchemaName} ! 1", session.Title);
    }

    [Fact]
    public void Schema_and_check_diagnostics_are_merged_in_document_order_and_a_duplicate_is_dropped()
    {
        // a: 1 is a schema error on a's value; the check's error on /a is the same node and severity, so it is dropped. The warning on /b stays.
        var check = new FakeConfigCheck(CheckUri)
        {
            Problems =
            [
                new ConfigCheckProblem(ConfigCheckSeverity.Error, "same", "/a"),
                new ConfigCheckProblem(ConfigCheckSeverity.Warning, "later", "/b"),
            ],
        };
        SchemaSession session = Session(check);

        SchemaValidation validation = session.Update(DocumentPath, Doc("{\n  \"a\": 1,\n  \"b\": \"y\"\n}"));

        Assert.Equal(2, validation.Diagnostics.Count);
        Assert.Equal(SchemaSeverity.Error, validation.Diagnostics[0].Severity);
        Assert.NotEqual("check:fake", validation.Diagnostics[0].KeywordLocation);
        Assert.Equal("fake: later", validation.Diagnostics[1].Message);
        Assert.Equal("check:fake", validation.Diagnostics[1].KeywordLocation);
    }
}
