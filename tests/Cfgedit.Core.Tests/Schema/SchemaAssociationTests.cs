using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The rules that choose a file's schema, in order: no schema, the command line, the user's pick, the in-file reference, the catalogs; and
/// the problems that a reference or a catalog can cause, which fall through to the next rule.
/// </summary>
public sealed class SchemaAssociationTests : IDisposable
{
    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-assoc-{Guid.NewGuid():N}");
    private readonly string _settingsPath;

    public SchemaAssociationTests()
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

    private string DocumentPath => Path.Combine(_folder, "app.json");

    private static ConfigDocument Doc(string schemaMember = "") =>
        ModelTestSupport.Parse("{" + (schemaMember.Length == 0 ? string.Empty : "\"$schema\": " + schemaMember + ", ") + "\"a\": 1}", StrictJson);

    // The JSON string of a value, with the escapes of this system's paths.
    private static string Q(string value) => JsonSerializer.Serialize(value);

    private CfgeditSettings Settings(string json)
    {
        File.WriteAllText(_settingsPath, json);
        return CfgeditSettings.Load(_settingsPath);
    }

    private static CfgeditSettings NoSettings() => CfgeditSettings.Defaults();

    private static SchemaCatalog? NoCatalogs(Uri uri) => null;

    // A catalog document as the loader would give it, from text.
    private static SchemaCatalog CatalogOf(Uri uri, string json)
    {
        var resolver = new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [uri.AbsoluteUri] = json })]);
        return SchemaCatalog.Parse(resolver.Load(uri));
    }

    [Fact]
    public void No_schema_option_wins_over_every_other_rule()
    {
        CfgeditSettings settings = Settings($$"""{ "schemas": [ { "file": {{Q(Path.GetFullPath(DocumentPath))}}, "schema": "https://example.test/pick.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.json")), new SchemaOptions(NoSchema: true), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
        Assert.Null(choice.Name);
        Assert.Null(choice.Problem);
    }

    [Fact]
    public void The_command_line_schema_wins_over_the_pick_and_the_file()
    {
        CfgeditSettings settings = Settings($$"""{ "schemas": [ { "file": {{Q(Path.GetFullPath(DocumentPath))}}, "schema": "https://example.test/pick.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(
            DocumentPath, Doc(Q("https://example.test/file.json")), new SchemaOptions("https://example.test/cli.json"), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.CommandLine, choice.Origin);
        Assert.Equal("https://example.test/cli.json", choice.Uri?.AbsoluteUri);
        Assert.Equal("cli", choice.Name);
    }

    [Fact]
    public void A_relative_command_line_schema_is_taken_from_the_current_folder()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, null, new SchemaOptions("relative-schema.json"), NoSettings(), NoCatalogs);

        Assert.Equal(SchemaOrigin.CommandLine, choice.Origin);
        Assert.Equal(new Uri(Path.GetFullPath("relative-schema.json")), choice.Uri);
        Assert.Equal("relative-schema", choice.Name);
    }

    [Fact]
    public void The_user_pick_wins_over_the_reference_in_the_file()
    {
        CfgeditSettings settings = Settings($$"""{ "schemas": [ { "file": {{Q(Path.GetFullPath(DocumentPath))}}, "schema": "https://example.test/pick.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.json")), new SchemaOptions(), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.UserPick, choice.Origin);
        Assert.Equal("https://example.test/pick.json", choice.Uri?.AbsoluteUri);
        Assert.Equal("pick", choice.Name);
    }

    [Fact]
    public void The_pick_none_gives_no_schema_even_when_the_file_has_a_reference()
    {
        CfgeditSettings settings = Settings($$"""{ "schemas": [ { "file": {{Q(Path.GetFullPath(DocumentPath))}}, "schema": null } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.json")), new SchemaOptions(), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.UserPick, choice.Origin);
        Assert.Null(choice.Uri);
        Assert.Null(choice.Name);
        Assert.Null(choice.Problem);
    }

    [Fact]
    public void A_relative_pick_is_taken_from_the_settings_folder()
    {
        CfgeditSettings settings = Settings($$"""{ "schemas": [ { "file": {{Q(Path.GetFullPath(DocumentPath))}}, "schema": "shared.schema.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, null, new SchemaOptions(), settings, NoCatalogs);

        Assert.Equal(new Uri(Path.Combine(_folder, "shared.schema.json")), choice.Uri);
        Assert.Equal("shared", choice.Name);
    }

    [Fact]
    public void The_in_file_reference_wins_over_a_catalog()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/catalog.json" ] }""");
        SchemaCatalog catalog = CatalogOf(new Uri("https://example.test/catalog.json"), """{ "schemas": [ { "name": "Catalog", "fileMatch": ["app.json"], "url": "catalog.schema.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.schema.json")), new SchemaOptions(), settings, uri => catalog);

        Assert.Equal(SchemaOrigin.File, choice.Origin);
        Assert.Equal("https://example.test/file.schema.json", choice.Uri?.AbsoluteUri);
        Assert.Equal("file", choice.Name);
    }

    [Fact]
    public void A_catalog_entry_gives_the_schema_and_its_name()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/catalog.json" ] }""");
        SchemaCatalog catalog = CatalogOf(new Uri("https://example.test/catalog.json"), """
            { "schemas": [ { "name": "Application", "fileMatch": ["app.json"], "url": "https://example.test/app.schema.json" } ] }
            """);

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), new SchemaOptions(), settings, uri => catalog);

        Assert.Equal(SchemaOrigin.Catalog, choice.Origin);
        Assert.Equal("https://example.test/app.schema.json", choice.Uri?.AbsoluteUri);
        Assert.Equal("Application", choice.Name);
        Assert.Null(choice.Problem);
    }

    [Fact]
    public void The_first_catalog_with_a_matching_entry_wins()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/first.json", "https://example.test/second.json" ] }""");
        SchemaCatalog first = CatalogOf(new Uri("https://example.test/first.json"), """{ "schemas": [ { "name": "A", "fileMatch": ["*.yaml"], "url": "a.json" } ] }""");
        SchemaCatalog second = CatalogOf(new Uri("https://example.test/second.json"), """{ "schemas": [ { "name": "B", "fileMatch": ["app.json"], "url": "b.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(
            DocumentPath, null, new SchemaOptions(), settings, uri => uri.AbsolutePath.EndsWith("first.json", StringComparison.Ordinal) ? first : second);

        Assert.Equal("B", choice.Name);
        Assert.Equal("https://example.test/b.json", choice.Uri?.AbsoluteUri);
    }

    [Fact]
    public void A_file_with_no_rule_that_applies_has_no_schema_and_no_problem()
    {
        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(), new SchemaOptions(), NoSettings(), NoCatalogs);

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
        Assert.Null(choice.Name);
        Assert.Null(choice.Problem);
    }

    [Theory]
    [InlineData("https://example.test/app.schema.json", "app")]
    [InlineData("https://example.test/schemas/App.JSON", "App")]
    [InlineData("https://example.test/schemas/plain", "plain")]
    [InlineData("https://example.test/schemas/tool.schema.json.json", "tool.schema.json")]
    [InlineData("https://example.test/schemas/", "schemas")]
    [InlineData("file:///etc/app/config.xsd", "config")]
    [InlineData("file:///etc/app/Config.XSD", "Config")]
    public void The_name_of_a_uri_is_its_last_segment_without_the_schema_suffix(string uri, string name)
    {
        Assert.Equal(name, SchemaAssociation.NameOf(new Uri(uri)));
    }

    [Fact]
    public void A_reference_that_is_not_a_uri_falls_through_and_the_problem_is_kept()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/catalog.json" ] }""");
        SchemaCatalog catalog = CatalogOf(new Uri("https://example.test/catalog.json"), """{ "schemas": [ { "name": "Catalog", "fileMatch": ["app.json"], "url": "c.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("http://")), new SchemaOptions(), settings, uri => catalog);

        Assert.Equal(SchemaOrigin.Catalog, choice.Origin);
        Assert.Equal("Catalog", choice.Name);
        Assert.Equal("'http://' is not a valid URI", choice.Problem);
    }

    [Fact]
    public void A_bad_pick_falls_through_to_the_reference_in_the_file_with_the_problem_kept()
    {
        CfgeditSettings settings = Settings($$"""{ "schemas": [ { "file": {{Q(Path.GetFullPath(DocumentPath))}}, "schema": "https://[bad" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q("https://example.test/file.json")), new SchemaOptions(), settings, NoCatalogs);

        Assert.Equal(SchemaOrigin.File, choice.Origin);
        Assert.Equal("https://example.test/file.json", choice.Uri?.AbsoluteUri);
        Assert.Equal("'https://[bad' is not a valid URI", choice.Problem);
    }

    [SkippableFact]
    public void A_windows_reference_is_the_file_schema_on_windows()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "A Windows path is a file schema only on Windows.");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q(@"C:\schemas\app.json")), new SchemaOptions(), NoSettings(), NoCatalogs);

        Assert.Equal(SchemaOrigin.File, choice.Origin);
        Assert.Equal(@"C:\schemas\app.json", choice.Uri?.LocalPath);
        Assert.Null(choice.Problem);
    }

    [SkippableFact]
    public void A_windows_reference_is_a_problem_that_falls_through_on_other_systems()
    {
        Skip.If(OperatingSystem.IsWindows(), "On Windows a Windows path is a file schema.");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, Doc(Q(@"C:\schemas\app.json")), new SchemaOptions(), NoSettings(), NoCatalogs);

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
        Assert.Equal(@"'C:\schemas\app.json' is a Windows path, which cannot be used on this system", choice.Problem);
    }

    [Fact]
    public void A_catalog_that_fails_to_load_is_a_problem_and_the_next_catalog_is_tried()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/broken.json", "https://example.test/good.json" ] }""");
        SchemaCatalog good = CatalogOf(new Uri("https://example.test/good.json"), """{ "schemas": [ { "name": "Good", "fileMatch": ["app.json"], "url": "g.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, null, new SchemaOptions(), settings, uri =>
        {
            if (uri.AbsolutePath.EndsWith("broken.json", StringComparison.Ordinal))
            {
                throw new CfgeditException("boom") { Path = uri.AbsoluteUri, Line = 2, Column = 5 };
            }

            return good;
        });

        Assert.Equal(SchemaOrigin.Catalog, choice.Origin);
        Assert.Equal("Good", choice.Name);
        Assert.Equal("catalog https://example.test/broken.json: boom at 2:5", choice.Problem);
    }

    [Fact]
    public void A_catalog_that_is_missing_gives_no_schema_and_says_so()
    {
        string missing = Path.Combine(_folder, "missing-catalog.json");
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ {{Q(missing.Replace('\\', '/'))}} ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, null, new SchemaOptions(), settings, _ => throw new CfgeditException("the file does not exist") { Path = missing });

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
        Assert.StartsWith("catalog ", choice.Problem, StringComparison.Ordinal);
        Assert.EndsWith(": the file does not exist", choice.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_catalog_with_no_entry_for_the_file_gives_no_schema()
    {
        CfgeditSettings settings = Settings($$"""{ "catalogs": [ "https://example.test/catalog.json" ] }""");
        SchemaCatalog catalog = CatalogOf(new Uri("https://example.test/catalog.json"), """{ "schemas": [ { "name": "X", "fileMatch": ["other.json"], "url": "x.json" } ] }""");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, null, new SchemaOptions(), settings, uri => catalog);

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
        Assert.Null(choice.Problem);
    }
}
