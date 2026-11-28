using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// <see cref="SchemaSession.Preview"/>: a scratch document is checked with the schema, and the session stays as it was. The cached validation of the
/// real document is the same instance after a preview, the choice and the title are unchanged, and a schema the preview names is not kept.
/// </summary>
public sealed class SchemaSessionPreviewTests
{
    private const string AppUri = "https://example.test/app.schema.json";
    private const string OtherUri = "https://example.test/other.schema.json";
    private const string DocumentPath = "/cfgedit-preview-tests/app.json";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    // "a" must be a string; "b" must be a number.
    private const string AppSchema = """
        { "type": "object", "properties": { "a": { "type": "string" }, "b": { "type": "number" } } }
        """;

    private const string OtherSchema = """
        { "type": "object", "properties": { "c": { "type": "boolean" } } }
        """;

    private static MapSchemaSource Documents() =>
        new(new Dictionary<string, string> { [AppUri] = AppSchema, [OtherUri] = OtherSchema });

    private static SchemaSession Session(params ISchemaSource[] sources) =>
        new(new SchemaOptions(), CfgeditSettings.Defaults(), sources);

    private static ConfigDocument Doc(string schemaUri, string body)
    {
        string members = schemaUri.Length == 0 ? body : "\"$schema\": \"" + schemaUri + "\", " + body;
        return ModelTestSupport.Parse("{" + members + "}", StrictJson);
    }

    [Fact]
    public void A_preview_leaves_the_cached_validation_of_the_real_document_the_same_instance()
    {
        SchemaSession session = Session(Documents());
        ConfigDocument real = Doc(AppUri, "\"a\": \"ok\", \"b\": 1");
        SchemaValidation before = session.Update(DocumentPath, real);

        SchemaValidation preview = session.Preview(DocumentPath, Doc(AppUri, "\"a\": 5, \"b\": 1"));
        SchemaValidation after = session.Update(DocumentPath, real);

        Assert.Single(preview.Diagnostics);
        Assert.Empty(before.Diagnostics);
        Assert.Same(before, after);
    }

    [Fact]
    public void A_preview_of_a_scratch_that_names_another_schema_keeps_the_choice_the_title_and_the_schema()
    {
        SchemaSession session = Session(Documents());
        ConfigDocument real = Doc(AppUri, "\"a\": \"ok\", \"b\": 1");
        session.Update(DocumentPath, real);
        string title = session.Title;
        Uri? uri = session.SchemaUri;

        SchemaValidation preview = session.Preview(DocumentPath, Doc(OtherUri, "\"c\": 1"));

        Assert.Single(preview.Diagnostics);
        Assert.Equal(title, session.Title);
        Assert.Equal(uri, session.SchemaUri);
        Assert.Equal("app", session.SchemaName);
        Assert.Empty(session.Update(DocumentPath, real).Diagnostics);
    }

    [Fact]
    public void A_preview_of_a_scratch_with_no_schema_has_no_diagnostics_and_the_real_document_keeps_its_own()
    {
        SchemaSession session = Session(Documents());
        ConfigDocument real = Doc(AppUri, "\"a\": 5");
        SchemaValidation before = session.Update(DocumentPath, real);
        Assert.Single(before.Diagnostics);

        SchemaValidation preview = session.Preview(DocumentPath, Doc(string.Empty, "\"a\": 5"));

        Assert.Empty(preview.Diagnostics);
        Assert.Same(before, session.Update(DocumentPath, real));
    }

    [Fact]
    public void A_preview_before_any_update_has_the_schema_the_scratch_chooses_and_leaves_no_current_schema()
    {
        SchemaSession session = Session(Documents());

        SchemaValidation preview = session.Preview(DocumentPath, Doc(AppUri, "\"a\": 5"));

        Assert.Single(preview.Diagnostics);
        Assert.Equal(string.Empty, session.Title);
        Assert.Equal(DocumentSchemaState.None, session.State);
    }

    [Fact]
    public void A_preview_of_a_missing_schema_reports_its_failure_without_recording_it_in_the_session()
    {
        SchemaSession session = Session(Documents());
        session.Update(DocumentPath, Doc(AppUri, "\"a\": \"ok\""));
        string title = session.Title;

        SchemaValidation preview = session.Preview(DocumentPath, Doc("https://example.test/missing.schema.json", "\"a\": 1"));

        Assert.Empty(preview.Diagnostics);
        Assert.Equal(title, session.Title);
        Assert.Equal(DocumentSchemaState.Ready, session.State);
    }
}
