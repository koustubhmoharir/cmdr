using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The state of a document's schema: None, Ready (with diagnostics placed on the tree and their positions), Unavailable for a remote URI that is not
/// embedded, and Failed for a schema that cannot be loaded, compiled or checked. None of these throws.
/// </summary>
public sealed class DocumentSchemaTests : IDisposable
{
    private const string SchemaUri = "https://example.test/app.schema.json";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;
    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")!;

    private readonly List<string> _files = [];

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string path in _files)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            else if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    private static SchemaResolver Resolver(params (string Uri, string Text)[] documents)
    {
        var map = new MapSchemaSource(documents.ToDictionary(document => document.Uri, document => document.Text));
        return new SchemaResolver([map, new EmbeddedSchemaSource()]);
    }

    private static SchemaChoice Choice(string uri) => new(new Uri(uri), SchemaOrigin.File, null, null);

    private const string AppSchema = """
        {
          "type": "object",
          "required": ["program"],
          "properties": {
            "port": { "type": "integer", "maximum": 65535 },
            "name": { "type": "string" }
          }
        }
        """;

    [Fact]
    public void A_choice_with_no_uri_is_none_and_checks_nothing()
    {
        DocumentSchema schema = DocumentSchema.Load(new SchemaChoice(null, SchemaOrigin.None, null, null), Resolver());

        Assert.Equal(DocumentSchemaState.None, schema.State);
        Assert.Null(schema.Message);
        Assert.Null(schema.Failure);
        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{\"port\": \"x\"}", StrictJson));
        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);
    }

    [Fact]
    public void A_ready_schema_places_its_errors_on_the_tree_in_document_order_with_their_positions()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));
        ConfigDocument document = ModelTestSupport.Parse("{\n  \"port\": 70000,\n  \"name\": 5\n}", StrictJson);

        SchemaValidation validation = schema.Validate(document);

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Null(validation.Failure);
        Assert.Equal(
            new[] { "missing required property program", "70000 is above the maximum 65535", "expected string, found number 5" },
            validation.Diagnostics.Select(item => item.Message));
        Assert.All(validation.Diagnostics, item => Assert.Equal(SchemaSeverity.Error, item.Severity));
        Assert.Equal((1, 1), SchemaValidation.PositionOf(document, validation.Diagnostics[0]));
        Assert.Equal((2, 11), SchemaValidation.PositionOf(document, validation.Diagnostics[1]));
        Assert.Equal((3, 11), SchemaValidation.PositionOf(document, validation.Diagnostics[2]));
    }

    [Fact]
    public void A_valid_document_has_no_diagnostics()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{\"program\": \"x\", \"port\": 80}", StrictJson));

        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);
    }

    [Fact]
    public void A_duplicate_key_is_a_warning_and_the_state_stays_ready()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{\"program\": \"a\", \"program\": \"b\"}", StrictJson));

        SchemaDiagnostic warning = Assert.Single(validation.Diagnostics);
        Assert.Equal(SchemaSeverity.Warning, warning.Severity);
        Assert.Equal("duplicate key; most readers use the last one", warning.Message);
        Assert.Equal(DocumentSchemaState.Ready, schema.State);
    }

    [Fact]
    public void A_remote_uri_that_no_source_has_is_unavailable_and_never_failed()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice("https://example.test/remote.json"), Resolver());

        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Equal("remote schemas are not fetched yet", schema.Message);
        Assert.Null(schema.Failure);
        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{}", StrictJson));
        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);
        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
    }

    [Fact]
    public void An_embedded_remote_uri_is_ready_without_the_network()
    {
        const string settingsUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json";
        DocumentSchema schema = DocumentSchema.Load(Choice(settingsUri), new SchemaResolver([new EmbeddedSchemaSource()]));

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{\"schemas\": 1}", StrictJson));
        SchemaDiagnostic error = Assert.Single(validation.Diagnostics);
        Assert.Equal("expected array, found number 1", error.Message);
    }

    [Fact]
    public void A_missing_file_is_failed_with_its_uri()
    {
        string path = Unique("missing.schema.json");
        var uri = new Uri(path);

        DocumentSchema schema = DocumentSchema.Load(new SchemaChoice(uri, SchemaOrigin.CommandLine, "missing", null), new SchemaResolver([new FileSchemaSource()]));

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("the file does not exist", schema.Message);
        Assert.Equal(uri.AbsoluteUri, schema.Failure?.Path);
    }

    [Fact]
    public void A_folder_is_failed_not_read()
    {
        string folder = Unique("schema-folder");
        Directory.CreateDirectory(folder);

        DocumentSchema schema = DocumentSchema.Load(Choice(new Uri(folder).AbsoluteUri), new SchemaResolver([new FileSchemaSource()]));

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("the file is a folder, not a schema", schema.Message);
    }

    [Fact]
    public void A_schema_that_does_not_parse_is_failed_with_its_position_in_the_message()
    {
        string path = Unique("broken.schema.json");
        File.WriteAllText(path, "{\n  \"type\": ,\n}");

        DocumentSchema schema = DocumentSchema.Load(Choice(new Uri(path).AbsoluteUri), new SchemaResolver([new FileSchemaSource()]));

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("expected a value but found ',' at 2:11", schema.Message);
        Assert.Equal(new Uri(path).AbsoluteUri, schema.Failure?.Path);
    }

    [Fact]
    public void A_schema_that_fails_when_an_instance_reaches_it_becomes_failed_and_stays_so()
    {
        const string text = """{ "properties": { "a": { "$ref": "https://example.test/none.json" } } }""";
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, text)));
        ConfigDocument document = ModelTestSupport.Parse("{\"a\": 1}", StrictJson);

        SchemaValidation first = schema.Validate(document);

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("schema not found: https://example.test/none.json", schema.Message);
        Assert.Empty(first.Diagnostics);
        Assert.Same(first.Failure, schema.Failure);
        Assert.Same(first.Failure, schema.Validate(ModelTestSupport.Parse("{}", StrictJson)).Failure);
    }

    [Fact]
    public void The_top_level_schema_reference_is_not_data_but_a_nested_or_non_string_one_is()
    {
        DocumentSchema schema = DocumentSchema.Load(
            Choice(SchemaUri),
            Resolver((SchemaUri, "{\"type\": \"object\", \"additionalProperties\": false, \"properties\": {\"o\": {\"additionalProperties\": false}}}")));

        SchemaValidation reference = schema.Validate(ModelTestSupport.Parse("{\"$schema\": \"s.json\"}", StrictJson));
        SchemaValidation nested = schema.Validate(ModelTestSupport.Parse("{\"o\": {\"$schema\": \"s.json\"}}", StrictJson));
        SchemaValidation number = schema.Validate(ModelTestSupport.Parse("{\"$schema\": 1}", StrictJson));

        Assert.Empty(reference.Diagnostics);
        Assert.Equal("property $schema is not allowed", Assert.Single(nested.Diagnostics).Message);
        Assert.Equal("property $schema is not allowed", Assert.Single(number.Diagnostics).Message);
    }

    [Fact]
    public void A_limit_fails_that_check_only_and_the_schema_stays_ready()
    {
        // Recursion only through "a": the limit depends on the document, so a document without "a" is checked normally afterwards.
        DocumentSchema schema = DocumentSchema.Load(
            Choice(SchemaUri),
            Resolver((SchemaUri, "{\"type\": \"object\", \"properties\": {\"a\": {\"$ref\": \"#/properties/a\"}}, \"required\": [\"b\"]}")));

        SchemaValidation looping = schema.Validate(ModelTestSupport.Parse("{\"a\": 1}", StrictJson));
        SchemaValidation next = schema.Validate(ModelTestSupport.Parse("{}", StrictJson));

        Assert.IsType<SchemaLimitException>(looping.Failure);
        Assert.StartsWith("schema recursion at ", looping.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Null(next.Failure);
        Assert.Equal("missing required property b", Assert.Single(next.Diagnostics).Message);
    }

    [Fact]
    public void A_format_with_no_instance_view_has_no_diagnostics_but_the_schema_is_ready()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("A=1\n", Formats.FromName("env")!));

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);
    }

    [Fact]
    public void A_comment_in_the_document_is_not_data_and_the_root_row_is_the_position_of_a_root_error()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));
        ConfigDocument document = ModelTestSupport.Parse("// settings\n{\n  \"name\": \"x\"\n}", Jsonc);

        SchemaValidation validation = schema.Validate(document);

        SchemaDiagnostic only = Assert.Single(validation.Diagnostics);
        Assert.Equal("missing required property program", only.Message);
        Assert.Equal((2, 1), SchemaValidation.PositionOf(document, only));
    }

    private string Unique(string name)
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-doc-{Guid.NewGuid():N}-{name}");
        _files.Add(path);
        return path;
    }
}
