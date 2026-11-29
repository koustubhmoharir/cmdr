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
        Assert.Equal("not in the cache", schema.Message);
        Assert.Equal(new[] { "https://example.test/remote.json" }, schema.MissingRemote.Select(uri => uri.AbsoluteUri));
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
        // A file that no source has: a remote one would be Unavailable (see the tests of remote documents below), not Failed.
        string missing = new Uri(Unique("none.json")).AbsoluteUri;
        string text = "{ \"properties\": { \"a\": { \"$ref\": \"" + missing + "\" } } }";
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, text)));
        ConfigDocument document = ModelTestSupport.Parse("{\"a\": 1}", StrictJson);

        SchemaValidation first = schema.Validate(document);

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal($"schema not found: {missing}", schema.Message);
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

    [Fact]
    public void Every_yaml_document_is_checked_with_the_same_schema_and_its_diagnostics_are_in_document_order()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));
        ConfigDocument document = ModelTestSupport.Parse("---\nprogram: a\n---\nport: 70000\nname: 5\n", EditTestSupport.Yaml);

        SchemaValidation validation = schema.Validate(document);

        // Diagnostics are ordered by position, then severity, then message: the port error and the missing program share the root row's start.
        Assert.Equal(
            new[] { "70000 is above the maximum 65535", "missing required property program", "expected string, found number 5" },
            validation.Diagnostics.Select(item => item.Message));
        Assert.Equal(new NodePath([new ItemStep(1), new ItemStep(0), new MemberStep("port", 0)]), validation.Diagnostics[0].Node);
        Assert.Equal(new NodePath([new ItemStep(1), new ItemStep(0)]), validation.Diagnostics[1].Node);
        Assert.Equal(new NodePath([new ItemStep(1), new ItemStep(0), new MemberStep("name", 0)]), validation.Diagnostics[2].Node);
        Assert.Equal((4, 7), SchemaValidation.PositionOf(document, validation.Diagnostics[0]));
        Assert.Equal((5, 7), SchemaValidation.PositionOf(document, validation.Diagnostics[2]));
    }

    [Fact]
    public void A_yaml_stream_with_one_unviewable_document_still_checks_the_others_and_warns()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, AppSchema)));
        ConfigDocument document = ModelTestSupport.Parse("---\nprogram: a\n---\nprogram: b\nport: 1e1000000001\n", EditTestSupport.Yaml);

        SchemaValidation validation = schema.Validate(document);

        Assert.Empty(validation.Diagnostics);
        Assert.Equal(
            new[] { "the number 1e1000000001 is outside the range that schema checks read in ---[1]" },
            validation.Warnings.Select(item => item.Message));
    }

    [Fact]
    public void A_top_level_schema_key_in_the_first_yaml_document_is_not_data()
    {
        const string schemaText = "{\"type\": \"object\", \"additionalProperties\": false, \"properties\": {\"name\": {\"type\": \"string\"}}}";
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, schemaText)));

        SchemaValidation first = schema.Validate(ModelTestSupport.Parse("$schema: s.json\nname: a\n", EditTestSupport.Yaml));
        Assert.Empty(first.Diagnostics);

        // A later document's $schema is data, so the schema reports it.
        SchemaValidation later = schema.Validate(ModelTestSupport.Parse("name: a\n---\n$schema: s.json\nname: b\n", EditTestSupport.Yaml));
        Assert.Single(later.Diagnostics);
        Assert.Equal(new NodePath([new ItemStep(1), new ItemStep(0), new MemberStep("$schema", 0)]), later.Diagnostics[0].Node);
    }

    [Fact]
    public void A_top_level_schema_key_in_toml_is_not_data()
    {
        const string schemaText = "{\"type\": \"object\", \"additionalProperties\": false, \"properties\": {\"name\": {\"type\": \"string\"}}}";
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, schemaText)));

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("\"$schema\" = \"s.json\"\nname = \"a\"\n", EditTestSupport.Toml));

        Assert.Empty(validation.Diagnostics);
    }

    [Fact]
    public void A_yaml_stream_suggests_the_first_documents_root_without_its_schema_key_and_treats_a_later_one_as_data()
    {
        const string schemaText = """
            {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "$schema": { "type": "string" },
                "name": { "type": "string" },
                "port": { "type": "integer" }
              }
            }
            """;
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, schemaText)));
        ConfigDocument document = ModelTestSupport.Parse("$schema: s.json\nname: a\n---\n$schema: s.json\nport: 2\n", EditTestSupport.Yaml);

        var first = schema.GuideFor(document, new NodePath([new ItemStep(0), new ItemStep(0), new MemberStep("name", 0)]));
        var second = schema.GuideFor(document, new NodePath([new ItemStep(1), new ItemStep(0), new MemberStep("port", 0)]));

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(new[] { "port" }, first.Value.Guide.Children(string.Empty).Suggestions.Select(suggestion => suggestion.Name));
        Assert.Equal(new[] { "name" }, second.Value.Guide.Children(string.Empty).Suggestions.Select(suggestion => suggestion.Name));
    }

    [Fact]
    public void An_alias_expansion_over_the_cap_is_a_warning_and_the_document_is_not_checked()
    {
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, "{\"type\": \"object\", \"required\": [\"missing\"]}")));
        const string text = """
            a: &a [x, x, x, x, x, x, x, x, x]
            b: &b [*a, *a, *a, *a, *a, *a, *a, *a, *a]
            c: &c [*b, *b, *b, *b, *b, *b, *b, *b, *b]
            d: &d [*c, *c, *c, *c, *c, *c, *c, *c, *c]
            e: &e [*d, *d, *d, *d, *d, *d, *d, *d, *d]
            f: *e
            """;

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse(text, EditTestSupport.Yaml));

        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);
        Assert.Equal(new[] { "aliases expand to more than 100000 values" }, validation.Warnings.Select(item => item.Message));
        Assert.Equal(SchemaUri, validation.Warnings[0].Location.AbsoluteUri);
    }

    [Fact]
    public void A_guide_for_a_node_is_the_guide_of_its_yaml_document_with_the_pointer_base_below_the_document_row()
    {
        const string schemaText = "{\"type\": \"object\", \"properties\": {\"b\": {\"description\": \"Bee\"}}}";
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, schemaText)));
        ConfigDocument document = ModelTestSupport.Parse("---\na: 1\n---\nb: 2\n", EditTestSupport.Yaml);

        var found = schema.GuideFor(document, new NodePath([new ItemStep(1), new ItemStep(0), new MemberStep("b", 0)]));

        Assert.NotNull(found);
        Assert.Equal(new NodePath([new ItemStep(1), new ItemStep(0)]), found.Value.RootPath);
        Assert.Equal("Bee", found.Value.Guide.Help("/b").Description);
        Assert.Null(schema.Guide(document));
    }

    [Fact]
    public void A_single_root_toml_document_has_a_guide_whose_pointers_are_below_the_root_table()
    {
        const string schemaText = "{\"type\": \"object\", \"properties\": {\"server\": {\"type\": \"object\", \"properties\": {\"port\": {\"description\": \"Port\"}}}}}";
        DocumentSchema schema = DocumentSchema.Load(Choice(SchemaUri), Resolver((SchemaUri, schemaText)));
        ConfigDocument document = ModelTestSupport.Parse("[server]\nport = 1\n", EditTestSupport.Toml);

        var found = schema.GuideFor(document, new NodePath([new ItemStep(0), new MemberStep("server", 0), new MemberStep("port", 0)]));

        Assert.NotNull(found);
        Assert.Equal(new NodePath([new ItemStep(0)]), found.Value.RootPath);
        Assert.Equal("Port", found.Value.Guide.Help("/server/port").Description);
        Assert.NotNull(schema.Guide(document));
    }

    private string Unique(string name)
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-doc-{Guid.NewGuid():N}-{name}");
        _files.Add(path);
        return path;
    }
}
