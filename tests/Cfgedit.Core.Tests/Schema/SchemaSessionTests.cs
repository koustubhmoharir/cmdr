using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The session that the editor and <c>--check</c> share: the title text, the cache per document instance, the reload only when the chosen URI
/// changes, and the problems that are listed instead of thrown.
/// </summary>
public sealed class SchemaSessionTests : IDisposable
{
    private const string AppUri = "https://example.test/app.schema.json";
    private const string OtherUri = "https://example.test/other.schema.json";
    private const string DocumentPath = "/cfgedit-session-tests/app.json";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private const string AppSchema = """
        { "type": "object", "properties": { "a": { "type": "string" }, "b": { "type": "string" } } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-session-{Guid.NewGuid():N}");

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static MapSchemaSource Documents(params (string Uri, string Text)[] documents) =>
        new(documents.ToDictionary(document => document.Uri, document => document.Text));

    private static SchemaSession Session(CfgeditSettings? settings = null, string? commandLine = null, bool noSchema = false, params ISchemaSource[] sources)
    {
        var options = new SchemaOptions(commandLine, noSchema);
        // No cache is given: a test never reads the user's schema cache. The embedded and the local sources are what the session used before.
        IReadOnlyList<ISchemaSource> given = sources.Length == 0 ? [new EmbeddedSchemaSource(), new FileSchemaSource()] : sources;
        return new SchemaSession(options, settings ?? CfgeditSettings.Defaults(), given);
    }

    private static ConfigDocument Doc(string schemaUri, string body = "\"a\": 1, \"b\": 2, \"x\": 1, \"x\": 2")
    {
        string members = schemaUri.Length == 0 ? body : "\"$schema\": \"" + schemaUri + "\", " + body;
        return ModelTestSupport.Parse("{" + members + "}", StrictJson);
    }

    [Fact]
    public void The_title_is_empty_before_any_update_and_for_a_file_with_no_schema()
    {
        SchemaSession session = Session();
        Assert.Equal(string.Empty, session.Title);

        session.Update(DocumentPath, Doc(string.Empty));

        Assert.Equal(string.Empty, session.Title);
        Assert.Equal(DocumentSchemaState.None, session.State);
    }

    [Fact]
    public void The_title_names_the_schema_with_its_error_and_warning_counts()
    {
        SchemaSession session = Session(sources: [Documents((AppUri, AppSchema))]);

        SchemaValidation validation = session.Update(DocumentPath, Doc(AppUri));

        Assert.Equal("schema: app ✗ 2 ! 1", session.Title);
        Assert.Equal(2, validation.Diagnostics.Count(item => item.Severity == SchemaSeverity.Error));
        Assert.Equal(1, validation.Diagnostics.Count(item => item.Severity == SchemaSeverity.Warning));
    }

    [Fact]
    public void The_error_part_is_shown_only_with_errors_and_the_warning_part_only_with_warnings()
    {
        SchemaSession errorsOnly = Session(sources: [Documents((AppUri, AppSchema))]);
        errorsOnly.Update(DocumentPath, Doc(AppUri, "\"a\": 1"));
        SchemaSession warningsOnly = Session(sources: [Documents((AppUri, AppSchema))]);
        warningsOnly.Update(DocumentPath, Doc(AppUri, "\"a\": \"x\", \"a\": \"y\""));
        SchemaSession clean = Session(sources: [Documents((AppUri, AppSchema))]);
        clean.Update(DocumentPath, Doc(AppUri, "\"a\": \"x\""));

        Assert.Equal("schema: app ✗ 1", errorsOnly.Title);
        Assert.Equal("schema: app ! 1", warningsOnly.Title);
        Assert.Equal("schema: app", clean.Title);
    }

    [Fact]
    public void The_title_of_a_failed_schema_is_failed_and_of_a_remote_one_is_unavailable()
    {
        SchemaSession failed = Session(sources: [Documents((AppUri, "{ \"type\": "))]);
        failed.Update(DocumentPath, Doc(AppUri));
        SchemaSession unavailable = Session(sources: [Documents()]);
        unavailable.Update(DocumentPath, Doc(OtherUri));

        Assert.Equal("schema: failed", failed.Title);
        Assert.Equal(DocumentSchemaState.Failed, failed.State);
        Assert.Equal("schema: unavailable", unavailable.Title);
        Assert.Equal(DocumentSchemaState.Unavailable, unavailable.State);
        Assert.Equal(new Uri(OtherUri), unavailable.SchemaUri);
        Assert.Equal("not in the cache", unavailable.SchemaMessage);
    }

    [Fact]
    public void The_default_sources_serve_the_embedded_settings_schema()
    {
        const string settingsUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json";
        SchemaSession session = Session();

        SchemaValidation validation = session.Update(DocumentPath, ModelTestSupport.Parse("{\"$schema\": \"" + settingsUri + "\", \"schemas\": 1}", StrictJson));

        Assert.Equal(DocumentSchemaState.Ready, session.State);
        Assert.Equal("schema: cfgedit-settings ✗ 1", session.Title);
        Assert.Equal("expected array, found number 1", Assert.Single(validation.Diagnostics).Message);
    }

    [Fact]
    public void The_same_document_instance_and_path_give_the_same_result_without_checking_again()
    {
        SchemaSession session = Session(sources: [Documents((AppUri, AppSchema))]);
        ConfigDocument document = Doc(AppUri);

        SchemaValidation first = session.Update(DocumentPath, document);
        SchemaValidation second = session.Update(DocumentPath, document);

        Assert.Same(first, second);
    }

    [Fact]
    public void A_new_document_instance_is_checked_again()
    {
        SchemaSession session = Session(sources: [Documents((AppUri, AppSchema))]);

        SchemaValidation first = session.Update(DocumentPath, Doc(AppUri));
        SchemaValidation second = session.Update(DocumentPath, Doc(AppUri, "\"a\": \"fine\""));

        Assert.NotSame(first, second);
        Assert.DoesNotContain(second.Diagnostics, item => item.Severity == SchemaSeverity.Error);
        Assert.Equal("schema: app", session.Title);
    }

    [Fact]
    public void Editing_the_reference_chooses_the_new_schema_and_the_old_one_is_not_used()
    {
        SchemaSession session = Session(sources: [Documents((AppUri, AppSchema), (OtherUri, "{ \"required\": [\"zz\"] }"))]);

        session.Update(DocumentPath, Doc(AppUri));
        Assert.Equal("schema: app ✗ 2 ! 1", session.Title);
        SchemaValidation other = session.Update(DocumentPath, Doc(OtherUri, "\"a\": 1"));

        Assert.Equal(new Uri(OtherUri), session.SchemaUri);
        Assert.Equal("missing required property zz", Assert.Single(other.Diagnostics).Message);
        Assert.Equal("schema: other ✗ 1", session.Title);
    }

    [Fact]
    public void A_pick_of_none_removes_the_schema_from_the_title()
    {
        string document = Path.Combine(_folder, "app.json");
        string settingsPath = WriteSettings($"{{ \"schemas\": [ {{ \"file\": {JsonSerializer.Serialize(document)}, \"schema\": null }} ] }}");
        SchemaSession session = Session(CfgeditSettings.Load(settingsPath), sources: [Documents((AppUri, AppSchema))]);

        session.Update(document, Doc(AppUri));

        Assert.Equal(string.Empty, session.Title);
        Assert.Equal(DocumentSchemaState.None, session.State);
    }

    [Fact]
    public void The_settings_problem_is_listed_once()
    {
        string settingsPath = WriteSettings("{ \"schemas\": 1 }");
        CfgeditSettings settings = CfgeditSettings.Load(settingsPath);

        SchemaSession session = Session(settings, sources: [Documents((AppUri, AppSchema))]);
        session.Update(DocumentPath, Doc(AppUri));
        session.Update(DocumentPath, Doc(AppUri));

        Assert.Equal(new[] { $"settings {settingsPath}:1:3: schemas must be an array" }, session.Problems);
    }

    [Fact]
    public void A_reference_that_is_not_a_uri_is_listed_as_a_problem_and_the_file_has_no_schema()
    {
        SchemaSession session = Session(sources: [Documents()]);

        session.Update(DocumentPath, ModelTestSupport.Parse("{\"$schema\": \"https://[bad\"}", StrictJson));

        Assert.Equal(new[] { "'https://[bad' is not a valid URI" }, session.Problems);
        Assert.Equal(DocumentSchemaState.None, session.State);
    }

    [Fact]
    public void A_catalog_that_does_not_exist_is_listed_and_the_file_has_no_schema()
    {
        string missing = Path.Combine(_folder, "missing.json");
        CfgeditSettings settings = CfgeditSettings.Load(WriteSettings($"{{ \"catalogs\": [ {JsonSerializer.Serialize(missing)} ] }}"));
        SchemaSession session = Session(settings, sources: [Documents()]);

        session.Update(DocumentPath, Doc(string.Empty));

        Assert.Equal(new[] { $"catalog {new Uri(missing).AbsoluteUri}: the file does not exist" }, session.Problems);
        Assert.Equal(string.Empty, session.Title);
    }

    [Fact]
    public void A_malformed_catalog_entry_is_listed_with_its_position()
    {
        string catalogPath = Path.Combine(_folder, "catalog.json");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(catalogPath, "{\n  \"schemas\": [ { \"name\": \"x\" } ]\n}");
        CfgeditSettings settings = CfgeditSettings.Load(WriteSettings($"{{ \"catalogs\": [ {JsonSerializer.Serialize(catalogPath)} ] }}"));
        SchemaSession session = Session(settings, sources: [new FileSchemaSource(), new EmbeddedSchemaSource()]);

        session.Update(DocumentPath, Doc(string.Empty));

        Assert.Equal(
            new[] { $"catalog {new Uri(catalogPath).AbsoluteUri}:2:16: schemas[0] is skipped: fileMatch must be an array of patterns" },
            session.Problems);
    }

    [Fact]
    public void A_path_that_cannot_be_a_path_does_not_throw()
    {
        SchemaSession session = Session(sources: [Documents()]);

        SchemaValidation validation = session.Update("bad\0/app.json", Doc(string.Empty));

        Assert.Empty(validation.Diagnostics);
        Assert.Equal(DocumentSchemaState.None, session.State);
    }

    [Fact]
    public void Command_line_no_schema_gives_no_schema_whatever_the_file_says()
    {
        SchemaSession session = Session(noSchema: true, sources: [Documents((AppUri, AppSchema))]);

        SchemaValidation validation = session.Update(DocumentPath, Doc(AppUri));

        Assert.Empty(validation.Diagnostics);
        Assert.Equal(string.Empty, session.Title);
    }

    private string WriteSettings(string text)
    {
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, text);
        return path;
    }
}
