using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>The SchemaStore catalog: its entries, the skipped malformed ones, the <c>fileMatch</c> glob, and the first entry that matches a file.</summary>
public sealed class SchemaCatalogTests
{
    private const string CatalogUri = "http://cfgedit.invalid/catalogs/main.json";

    private static SchemaCatalog Catalog(string json)
    {
        var resolver = new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [CatalogUri] = json })]);
        return SchemaCatalog.Parse(resolver.Load(new Uri(CatalogUri)));
    }

    [Theory]
    [InlineData("package.json", "/proj/package.json", true)]
    [InlineData("package.json", @"C:\proj\package.json", true)]
    [InlineData("package.json", "C:/proj/package.json", true)]
    [InlineData("package.json", "/proj/package.json.bak", false)]
    [InlineData("package.json", "/proj/mypackage.json", false)]
    [InlineData("*.json", "/a/b/x.json", true)]
    [InlineData("*.json", @"x\y\z.json", true)]
    [InlineData("*.json", "/a/x.json.txt", false)]
    [InlineData("*.json", "/a/x.jsonc", false)]
    [InlineData("*.json", "/a/.json", true)]
    [InlineData("**/.github/workflows/*.yml", "/repo/.github/workflows/ci.yml", true)]
    [InlineData("**/.github/workflows/*.yml", @"C:\repo\.github\workflows\ci.yml", true)]
    [InlineData("**/.github/workflows/*.yml", ".github/workflows/ci.yml", true)]
    [InlineData("**/.github/workflows/*.yml", "/repo/.github/workflows/sub/ci.yml", false)]
    [InlineData("**/.github/workflows/*.yml", "/repo/x.github/workflows/ci.yml", false)]
    [InlineData("**/.github/workflows/*.yml", "/repo/.github/workflows/ci.yaml", false)]
    [InlineData(".vscode/settings.json", "/proj/.vscode/settings.json", true)]
    [InlineData(".vscode/settings.json", @"C:\proj\.vscode\settings.json", true)]
    [InlineData(".vscode/settings.json", "/proj/x.vscode/settings.json", false)]
    [InlineData(".vscode/settings.json", "/proj/.vscode/settings.json.bak", false)]
    [InlineData("*.min.json", "/a/app.min.json", true)]
    [InlineData("?", "/a/x", true)]
    [InlineData("?", "/a/xy", false)]
    [InlineData("?", "/a/", false)]
    [InlineData("?", "/a/\U0001F600", true)]
    [InlineData("a?c", "/d/abc", true)]
    [InlineData("a?c", "/d/ac", false)]
    [InlineData("/abs/app.json", "/abs/app.json", true)]
    [InlineData("/abs/app.json", "/x/abs/app.json", false)]
    [InlineData("src/**/x.json", "/p/src/a/b/x.json", true)]
    [InlineData("src/*/x.json", "/p/src/a/b/x.json", false)]
    [InlineData("src/*/x.json", @"\p\src\a\x.json", true)]
    [InlineData("**", "/a/b", true)]
    public void The_glob_matches_the_table(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, CatalogGlob.Matches(pattern, path));
    }

    [SkippableFact]
    public void Names_compare_case_insensitively_on_windows_and_macos()
    {
        Skip.IfNot(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Case is significant on this system, so the names differ here.");

        Assert.True(CatalogGlob.Matches("PACKAGE.JSON", "/p/package.json"));
    }

    [SkippableFact]
    public void Names_compare_case_sensitively_on_linux()
    {
        Skip.If(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Case is ignored on this system.");

        Assert.False(CatalogGlob.Matches("PACKAGE.JSON", "/p/package.json"));
    }

    [Fact]
    public void Entries_are_read_with_their_fields_and_the_url_resolved_against_the_catalog()
    {
        SchemaCatalog catalog = Catalog("""
            {
              "$comment": "unknown members are ignored",
              "schemas": [
                { "name": "App", "description": "The app.", "fileMatch": ["app.json", "!*.min.json"], "url": "schemas/app.schema.json", "extra": 1 },
                { "name": "Pom", "fileMatch": ["pom.xml"], "url": "https://example.test/pom.xsd", "xmlNamespace": "urn:pom" }
              ]
            }
            """);

        Assert.Empty(catalog.Warnings);
        Assert.Equal(2, catalog.Entries.Count);
        CatalogEntry app = catalog.Entries[0];
        Assert.Equal("App", app.Name);
        Assert.Equal("The app.", app.Description);
        Assert.Equal(["app.json", "!*.min.json"], app.FileMatch);
        Assert.Equal("http://cfgedit.invalid/catalogs/schemas/app.schema.json", app.Url.AbsoluteUri);
        Assert.Null(app.XmlNamespace);
        CatalogEntry pom = catalog.Entries[1];
        Assert.Equal("https://example.test/pom.xsd", pom.Url.AbsoluteUri);
        Assert.Equal("urn:pom", pom.XmlNamespace);
    }

    [Theory]
    [InlineData("""{"schemas": [{"description": "x", "fileMatch": ["a"], "url": "u"}]}""", "schemas[0] is skipped: name must be a non-empty string")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": "a", "url": "u"}]}""", "schemas[0] is skipped: fileMatch must be an array of patterns")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": [], "url": "u"}]}""", "schemas[0] is skipped: fileMatch must be an array of patterns")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": ["a"]}]}""", "schemas[0] is skipped: url must be a non-empty string")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": [""], "url": "u"}]}""", "schemas[0] is skipped: each fileMatch pattern must be a non-empty string")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": ["!"], "url": "u"}]}""", "schemas[0] is skipped: each fileMatch pattern must be a non-empty string")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": ["a"], "url": "u", "description": 5}]}""", "schemas[0] is skipped: description must be a string")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": ["a"], "url": "u", "xmlNamespace": 1}]}""", "schemas[0] is skipped: xmlNamespace must be a string")]
    [InlineData("""{"schemas": [{"name": "n", "fileMatch": ["a"], "url": "http://[bad"}]}""", "schemas[0] is skipped: url 'http://[bad' is not a valid URI")]
    [InlineData("""{"schemas": ["text"]}""", "schemas[0] is skipped: it must be an object")]
    [InlineData("""{"schemas": {}}""", "schemas must be an array")]
    [InlineData("""["not", "an", "object"]""", "the catalog must be a JSON object")]
    public void A_malformed_entry_is_skipped_with_a_warning_saying_why(string json, string message)
    {
        SchemaCatalog catalog = Catalog(json);

        Assert.Empty(catalog.Entries);
        SchemaWarning warning = Assert.Single(catalog.Warnings);
        Assert.Equal(message, warning.Message);
    }

    [Fact]
    public void A_malformed_entry_does_not_stop_the_well_formed_ones_and_its_position_is_kept()
    {
        SchemaCatalog catalog = Catalog("{\n  \"schemas\": [\n    { \"name\": \"bad\" },\n    { \"name\": \"good\", \"fileMatch\": [\"g.json\"], \"url\": \"g.json\" }\n  ]\n}");

        CatalogEntry entry = Assert.Single(catalog.Entries);
        Assert.Equal("good", entry.Name);
        SchemaWarning warning = Assert.Single(catalog.Warnings);
        Assert.Equal("schemas[0] is skipped: fileMatch must be an array of patterns", warning.Message);
        Assert.Equal(3, warning.Line);
        Assert.Equal(5, warning.Column);
    }

    [Fact]
    public void The_first_entry_that_matches_wins()
    {
        SchemaCatalog catalog = Catalog("""
            { "schemas": [
              { "name": "Generic", "fileMatch": ["*.json"], "url": "generic.json" },
              { "name": "Package", "fileMatch": ["package.json"], "url": "package.json" }
            ] }
            """);

        Assert.Equal("Generic", catalog.Match("/proj/package.json")?.Name);
    }

    [Fact]
    public void An_exclusion_removes_a_file_that_a_pattern_matches()
    {
        SchemaCatalog catalog = Catalog("""
            { "schemas": [
              { "name": "Json", "fileMatch": ["*.json", "!*.min.json"], "url": "j.json" }
            ] }
            """);

        Assert.Equal("Json", catalog.Match(@"C:\a\x.json")?.Name);
        Assert.Null(catalog.Match("/a/x.min.json"));
        Assert.Null(catalog.Match("/a/x.yaml"));
    }

    [Fact]
    public void A_file_matched_only_by_an_exclusion_is_not_matched()
    {
        SchemaCatalog catalog = Catalog("""{ "schemas": [ { "name": "X", "fileMatch": ["!*.min.json"], "url": "x.json" } ] }""");

        Assert.Null(catalog.Match("/a/x.json"));
    }
}
