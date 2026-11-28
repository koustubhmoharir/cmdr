using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The hosted schema (<see cref="SchemaOptions.HostSchema"/>): it is the schema of the file before every other rule, with origin Host, no problem,
/// and the name the URI gives. The rules it overrides are the command line's, the settings' pick, the file's reference and the catalogs.
/// </summary>
public sealed class SchemaAssociationHostTests : IDisposable
{
    private const string HostUri = "https://example.test/app.schema.json";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-host-assoc-{Guid.NewGuid():N}");
    private readonly string _settingsPath;

    public SchemaAssociationHostTests()
    {
        Directory.CreateDirectory(_folder);
        _settingsPath = Path.Combine(_folder, "settings.json");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static string DocumentPath => Path.Combine(Path.GetTempPath(), "host-tests", "app.json");

    private static Uri Host => new(HostUri);

    private static ConfigDocument Doc(string schemaMember = "") =>
        ModelTestSupport.Parse("{" + (schemaMember.Length == 0 ? string.Empty : "\"$schema\": " + schemaMember + ", ") + "\"a\": 1}", StrictJson);

    private static string Q(string value) => JsonSerializer.Serialize(value);

    private static SchemaCatalog? NoCatalogs(Uri uri) => null;

    private static SchemaOptions Hosted(string? schema = null, bool noSchema = false) => new(schema, noSchema, Host, "cmdr");

    private CfgeditSettings Settings(string json)
    {
        File.WriteAllText(_settingsPath, json);
        return CfgeditSettings.Load(_settingsPath);
    }

    private static SchemaCatalog CatalogOf(Uri uri, string json)
    {
        var resolver = new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [uri.AbsoluteUri] = json })]);
        return SchemaCatalog.Parse(resolver.Load(uri));
    }

    [Fact]
    public void The_host_schema_is_the_choice_with_origin_host_and_no_problem()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(Host, choice.Uri);
        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Null(choice.Problem);
        Assert.Null(choice.Locations);
    }

    [Fact]
    public void The_name_is_the_one_the_uri_gives_not_the_host_name()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal("app", choice.Name);
    }

    [Fact]
    public void The_host_schema_wins_over_a_settings_pick_for_the_file()
    {
        CfgeditSettings settings = CfgeditSettings.Defaults().WithPick(DocumentPath, "https://example.test/picked.schema.json");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted(), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void A_settings_pick_of_none_does_not_stop_the_host_schema()
    {
        CfgeditSettings settings = CfgeditSettings.Defaults().WithPick(DocumentPath, null);

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted(), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void The_host_schema_wins_over_a_schema_the_file_names()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.schema.json")), Hosted(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void The_host_schema_wins_over_a_catalog_entry()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/catalog.json" ] }""");
        SchemaCatalog catalog = CatalogOf(new Uri("https://example.test/catalog.json"), """
            { "schemas": [ { "name": "Catalog", "fileMatch": ["app.json"], "url": "https://example.test/catalog.schema.json" } ] }
            """);

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted(), settings, uri => catalog);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void The_host_schema_wins_over_the_command_line_schema()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted("https://example.test/cli.schema.json"), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void The_host_schema_wins_over_no_schema()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), Hosted(noSchema: true), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void The_host_schema_is_chosen_for_a_missing_document()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, null, Hosted(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.Host, choice.Origin);
        Assert.Equal(Host, choice.Uri);
    }

    [Fact]
    public void Without_a_host_schema_the_rules_are_unchanged()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.schema.json")), new SchemaOptions(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.File, choice.Origin);
        Assert.Equal("https://example.test/file.schema.json", choice.Uri?.AbsoluteUri);
    }

    [Fact]
    public void The_host_name_option_is_kept_on_the_options_record()
    {
        SchemaOptions options = Hosted();

        Assert.Equal(Host, options.HostSchema);
        Assert.Equal("cmdr", options.HostName);
        Assert.Null(new SchemaOptions().HostSchema);
    }
}
