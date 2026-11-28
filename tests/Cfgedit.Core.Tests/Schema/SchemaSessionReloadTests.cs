using System.Text;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The session with remote documents: Reload loads the schema again (so a document fetched since is used), the missing remote documents are listed, and
/// an https catalog is read through the cache like a schema. Each test uses its own folder under the temporary folder.
/// </summary>
public sealed class SchemaSessionReloadTests : IDisposable
{
    private const string AppUri = "https://example.test/app.schema.json";
    private const string CatalogUri = "https://example.test/catalog.json";
    private const string DocumentPath = "/cfgedit-session-reload/app.json";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-session-reload-{Guid.NewGuid():N}");

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // A source whose documents the test changes between loads: a remote document arrives as a fetch would put it.
    private sealed class Documents : ISchemaSource
    {
        public Dictionary<string, string> Texts { get; } = [];

        public string? Load(Uri uri) => Texts.TryGetValue(uri.AbsoluteUri, out string? text) ? text : null;
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Reload_loads_the_schema_again_so_a_document_that_arrived_since_is_used()
    {
        var documents = new Documents();
        var session = new SchemaSession(new SchemaOptions(AppUri), CfgeditSettings.Defaults(), [documents, new EmbeddedSchemaSource()]);
        var document = ModelTestSupport.Parse("{\"a\": 1}", StrictJson);

        session.Update(DocumentPath, document);

        Assert.Equal(DocumentSchemaState.Unavailable, session.State);
        Assert.Equal(new[] { AppUri }, session.MissingRemote.Select(uri => uri.AbsoluteUri));

        documents.Texts[AppUri] = "{\"required\": [\"zz\"]}";
        session.Update(DocumentPath, document);
        Assert.Equal(DocumentSchemaState.Unavailable, session.State);

        session.Reload();
        Assert.Empty(session.MissingRemote);
        SchemaValidation validation = session.Update(DocumentPath, document);

        Assert.Equal(DocumentSchemaState.Ready, session.State);
        Assert.Equal("schema: app ✗ 1", session.Title);
        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal("missing required property zz", diagnostic.Message);
    }

    [Fact]
    public void Reload_keeps_the_settings_and_the_problems()
    {
        var settings = CfgeditSettings.Defaults();
        var session = new SchemaSession(new SchemaOptions(null), settings, [new Documents(), new EmbeddedSchemaSource()]);
        session.Update(DocumentPath, ModelTestSupport.Parse("{}", StrictJson));

        session.Reload();

        Assert.Equal(DocumentSchemaState.None, session.State);
        Assert.Same(settings, session.Settings);
        Assert.Empty(session.Problems);
    }

    [Fact]
    public void An_https_catalog_in_the_cache_names_the_schema_for_a_file_and_the_schema_is_read_from_the_cache()
    {
        Directory.CreateDirectory(_folder);
        var cache = new SchemaCache(_folder);
        Assert.Null(cache.Write(new Uri(CatalogUri), Utf8("{ \"schemas\": [ { \"name\": \"App\", \"fileMatch\": [\"app.json\"], \"url\": \"" + AppUri + "\" } ] }"), null, null));
        Assert.Null(cache.Write(new Uri(AppUri), Utf8("{ \"required\": [\"a\"] }"), null, null));
        string settingsPath = Path.Combine(_folder, "settings.json");
        File.WriteAllText(settingsPath, "{ \"catalogs\": [\"" + CatalogUri + "\"] }");
        var session = new SchemaSession(new SchemaOptions(null), CfgeditSettings.Load(settingsPath), SchemaSession.DefaultSources(cache));

        SchemaValidation validation = session.Update(DocumentPath, ModelTestSupport.Parse("{}", StrictJson));

        Assert.Equal(new Uri(AppUri), session.SchemaUri);
        Assert.Equal(DocumentSchemaState.Ready, session.State);
        Assert.Equal("missing required property a", Assert.Single(validation.Diagnostics).Message);
        Assert.Empty(session.MissingRemote);
    }

    [Fact]
    public void A_missing_https_catalog_is_listed_as_missing_and_the_next_rule_applies_meanwhile()
    {
        Directory.CreateDirectory(_folder);
        const string missingCatalog = "https://example.test/not-cached-catalog.json";
        var cache = new SchemaCache(_folder);
        Assert.Null(cache.Write(new Uri(CatalogUri), Utf8("{ \"schemas\": [ { \"name\": \"App\", \"fileMatch\": [\"app.json\"], \"url\": \"" + AppUri + "\" } ] }"), null, null));
        Assert.Null(cache.Write(new Uri(AppUri), Utf8("{}"), null, null));
        string settingsPath = Path.Combine(_folder, "settings.json");
        File.WriteAllText(settingsPath, "{ \"catalogs\": [\"" + missingCatalog + "\", \"" + CatalogUri + "\"] }");
        var session = new SchemaSession(new SchemaOptions(null), CfgeditSettings.Load(settingsPath), SchemaSession.DefaultSources(cache));

        session.Update(DocumentPath, ModelTestSupport.Parse("{}", StrictJson));

        Assert.Equal(new Uri(AppUri), session.SchemaUri);
        Assert.Equal(DocumentSchemaState.Ready, session.State);
        Assert.Equal(new[] { missingCatalog }, session.MissingRemote.Select(uri => uri.AbsoluteUri));
        Assert.Contains(session.Problems, problem => problem.StartsWith("catalog " + missingCatalog + ": ", StringComparison.Ordinal));
    }
}
