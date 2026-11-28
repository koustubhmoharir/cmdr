using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;
using Shared.Core;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The hosted session: the host's schema is chosen for the file, and a <c>$schema</c> that names another URI gets one warning on its value, in
/// <see cref="SchemaSession.Update"/> and <see cref="SchemaSession.Preview"/>. The warning is never merged away, and nothing is added when the file
/// names the same URI, names no schema, or the warning does not apply.
/// </summary>
public sealed class SchemaSessionHostTests
{
    private const string HostUri = "https://example.test/app.schema.json";
    private const string OtherUri = "https://example.test/other.schema.json";
    private const string DocumentPath = "/host-session-tests/app.json";
    private const string HostName = "cmdr";

    // "a" must be a string, so {"a": 1} has a schema error on a's value.
    private const string Schema = """
        { "type": "object", "properties": { "a": { "type": "string" }, "b": { "type": "string" } } }
        """;

    private const string Warning = "this file names {0}; cmdr checks it with " + HostUri;

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static SchemaSession Session(params IConfigCheck[] checks) =>
        new(
            new SchemaOptions(HostSchema: new Uri(HostUri), HostName: HostName),
            CfgeditSettings.Defaults(),
            [new MapSchemaSource(new Dictionary<string, string> { [HostUri] = Schema, [OtherUri] = Schema })],
            checks);

    private static ConfigDocument Doc(string text) => ModelTestSupport.Parse(text, StrictJson);

    private static SchemaDiagnostic? Mismatch(SchemaValidation validation) =>
        validation.Diagnostics.SingleOrDefault(item => item.KeywordLocation == "host:schema");

    [Fact]
    public void The_host_schema_is_the_session_schema_whatever_the_file_names()
    {
        SchemaSession session = Session();

        session.Update(DocumentPath, Doc($$"""{ "$schema": "{{OtherUri}}", "a": 1 }"""));

        Assert.Equal(new Uri(HostUri), session.SchemaUri);
        Assert.Equal("app", session.SchemaName);
    }

    [Fact]
    public void A_different_schema_named_by_the_file_gets_one_warning_on_its_value()
    {
        SchemaSession session = Session();
        ConfigDocument document = Doc($$"""{ "$schema": "{{OtherUri}}", "a": "x" }""");

        SchemaValidation validation = session.Update(DocumentPath, document);

        SchemaDiagnostic warning = Assert.Single(validation.Diagnostics);
        Assert.Equal(string.Format(Warning, OtherUri), warning.Message);
        Assert.Equal(SchemaSeverity.Warning, warning.Severity);
        Assert.Equal("/$schema", warning.InstanceLocation);
        Assert.Equal("host:schema", warning.KeywordLocation);
        Assert.NotNull(warning.Node);
        Assert.Equal(PartKind.Value, warning.Part);
    }

    [Fact]
    public void The_warning_is_placed_on_the_value_of_the_schema_member()
    {
        SchemaSession session = Session();
        ConfigDocument document = Doc($$"""{ "$schema": "{{OtherUri}}", "a": "x" }""");

        SchemaDiagnostic warning = Assert.Single(session.Update(DocumentPath, document).Diagnostics);

        (int line, int column) = SchemaValidation.PositionOf(document, warning);
        // The value's quote is the 14th character of the line: "{ " then the 11-character key, its colon and a space.
        Assert.Equal(1, line);
        Assert.Equal(14, column);
    }

    [Fact]
    public void No_warning_when_the_file_names_the_same_uri()
    {
        SchemaSession session = Session();

        SchemaValidation validation = session.Update(DocumentPath, Doc($$"""{ "$schema": "{{HostUri}}", "a": "x" }"""));

        Assert.Null(Mismatch(validation));
        Assert.Empty(validation.Diagnostics);
    }

    [Fact]
    public void No_warning_when_the_file_names_no_schema()
    {
        SchemaSession session = Session();

        SchemaValidation validation = session.Update(DocumentPath, Doc("""{ "a": "x" }"""));

        Assert.Empty(validation.Diagnostics);
    }

    [Fact]
    public void A_reference_that_is_not_a_uri_is_different_and_its_text_is_shown()
    {
        SchemaSession session = Session();

        SchemaDiagnostic warning = Assert.Single(session.Update(DocumentPath, Doc("""{ "$schema": "https://", "a": "x" }""")).Diagnostics);

        Assert.Equal(string.Format(Warning, "https://"), warning.Message);
    }

    [Fact]
    public void The_warning_is_in_the_preview_too()
    {
        SchemaSession session = Session();
        session.Update(DocumentPath, Doc("""{ "a": "x" }"""));

        SchemaValidation preview = session.Preview(DocumentPath, Doc($$"""{ "$schema": "{{OtherUri}}", "a": "x" }"""));

        Assert.Equal(string.Format(Warning, OtherUri), Assert.Single(preview.Diagnostics).Message);
    }

    [Fact]
    public void The_preview_of_a_matching_reference_has_no_warning()
    {
        SchemaSession session = Session();

        SchemaValidation preview = session.Preview(DocumentPath, Doc($$"""{ "$schema": "{{HostUri}}", "a": "x" }"""));

        Assert.Empty(preview.Diagnostics);
    }

    [Fact]
    public void The_warning_is_kept_beside_a_check_warning_on_the_same_node()
    {
        var check = new FakeConfigCheck(HostUri, "fake")
        {
            Problems = [new ConfigCheckProblem(ConfigCheckSeverity.Warning, "about the schema", "/$schema")],
        };
        SchemaSession session = Session(check);

        SchemaValidation validation = session.Update(DocumentPath, Doc($$"""{ "$schema": "{{OtherUri}}", "a": "x" }"""));

        Assert.Equal(2, validation.Diagnostics.Count);
        Assert.Contains(validation.Diagnostics, item => item.Message == "fake: about the schema");
        Assert.NotNull(Mismatch(validation));
    }

    [Fact]
    public void The_last_schema_member_is_the_one_compared()
    {
        SchemaSession session = Session();
        // The last $schema is the reference (SchemaReference.Find): it names another URI, so the warning is about it, not the first.
        string text = $$"""{ "$schema": "{{HostUri}}", "$schema": "{{OtherUri}}", "a": "x" }""";

        SchemaValidation validation = session.Update(DocumentPath, Doc(text));

        Assert.Equal(string.Format(Warning, OtherUri), Assert.Single(validation.Diagnostics).Message);
    }

    [Fact]
    public void The_title_counts_the_warning()
    {
        SchemaSession session = Session();

        session.Update(DocumentPath, Doc($$"""{ "$schema": "{{OtherUri}}", "a": "x" }"""));

        Assert.Equal("schema: app ! 1", session.Title);
    }
}
