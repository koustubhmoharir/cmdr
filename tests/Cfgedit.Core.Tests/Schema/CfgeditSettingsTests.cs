using System.Text.Json;
using Cfgedit.Core.Schema;
using Shared.Core;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The settings file: its shape, the picks and catalogs it gives, the exact problem text for a file that is not used, and the rule that a
/// missing or unreadable file never throws.
/// </summary>
public sealed class CfgeditSettingsTests : IDisposable
{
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
        }
    }

    [Fact]
    public void A_missing_file_gives_the_defaults_without_a_problem()
    {
        string path = Unique("missing-settings.json");

        CfgeditSettings settings = CfgeditSettings.Load(path);

        Assert.Null(settings.Problem);
        Assert.Empty(settings.Picks);
        Assert.Empty(settings.Catalogs);
        Assert.Equal(path, settings.FilePath);
        Assert.Null(settings.PickFor(Path.Combine(Path.GetTempPath(), "app.json")));
    }

    [Fact]
    public void A_path_that_is_not_a_file_name_gives_the_defaults_without_throwing()
    {
        CfgeditSettings settings = CfgeditSettings.Load("bad\0name.json");

        Assert.Null(settings.Problem);
        Assert.Empty(settings.Picks);
    }

    [Fact]
    public void The_defaults_have_nothing_set()
    {
        CfgeditSettings settings = CfgeditSettings.Defaults();

        Assert.Null(settings.FilePath);
        Assert.Empty(settings.Picks);
        Assert.Empty(settings.Catalogs);
        Assert.Null(settings.Problem);
    }

    [Fact]
    public void The_default_path_is_settings_json_beside_the_recent_files_store()
    {
        string? store = RecentFiles.DefaultStorePathFor("cfgedit");
        string? path = CfgeditSettings.DefaultPath();

        Assert.NotNull(store);
        Assert.NotNull(path);
        Assert.Equal("settings.json", Path.GetFileName(path));
        Assert.Equal(Path.GetDirectoryName(store), Path.GetDirectoryName(path));
    }

    [Fact]
    public void Picks_and_catalogs_are_read_and_comments_are_allowed()
    {
        string app = AbsolutePath("app.json");
        string other = AbsolutePath("other.json");
        string path = WriteSettings($$"""
            // the user's settings
            {
              "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json",
              "schemas": [
                { "file": {{Json(app)}}, "schema": {{Json(AbsolutePath("app.schema.json"))}} },
                /* none for this one */
                { "file": {{Json(other)}}, "schema": null }
              ],
              "catalogs": [ {{Json(AbsolutePath("catalog.json"))}} ]
            }
            """);

        CfgeditSettings settings = CfgeditSettings.Load(path);

        Assert.Null(settings.Problem);
        Assert.Equal(2, settings.Picks.Count);
        Assert.Equal(AbsolutePath("app.schema.json"), settings.Picks[0].Schema);
        Assert.Null(settings.Picks[1].Schema);
        Assert.Equal([AbsolutePath("catalog.json")], settings.Catalogs);
        Assert.Equal(path, settings.FilePath);
    }

    [Fact]
    public void A_pick_is_found_for_the_same_full_path_and_for_no_other()
    {
        string app = AbsolutePath("app.json");
        CfgeditSettings settings = CfgeditSettings.Load(WriteSettings($$"""{ "schemas": [ { "file": {{Json(app)}}, "schema": null } ] }"""));

        Assert.NotNull(settings.PickFor(app));
        Assert.Null(settings.PickFor(AbsolutePath("app.json.bak")));
        Assert.Null(settings.PickFor(AbsolutePath("sub/app.json")));
    }

    [SkippableFact]
    public void A_pick_matches_a_path_with_other_case_where_names_ignore_case()
    {
        Skip.IfNot(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Names are case-sensitive on this system.");
        string app = AbsolutePath("App.json");
        CfgeditSettings settings = CfgeditSettings.Load(WriteSettings($$"""{ "schemas": [ { "file": {{Json(app)}}, "schema": null } ] }"""));

        Assert.NotNull(settings.PickFor(AbsolutePath("app.json")));
    }

    [SkippableFact]
    public void A_pick_does_not_match_a_path_with_other_case_where_names_are_case_sensitive()
    {
        Skip.If(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Names ignore case on this system.");
        string app = AbsolutePath("App.json");
        CfgeditSettings settings = CfgeditSettings.Load(WriteSettings($$"""{ "schemas": [ { "file": {{Json(app)}}, "schema": null } ] }"""));

        Assert.Null(settings.PickFor(AbsolutePath("app.json")));
    }

    [Fact]
    public void The_first_pick_for_a_file_is_the_one_used()
    {
        string app = AbsolutePath("app.json");
        CfgeditSettings settings = CfgeditSettings.Load(WriteSettings($$"""
            { "schemas": [
              { "file": {{Json(app)}}, "schema": {{Json(AbsolutePath("first.json"))}} },
              { "file": {{Json(app)}}, "schema": {{Json(AbsolutePath("second.json"))}} }
            ] }
            """));

        Assert.Equal(AbsolutePath("first.json"), settings.PickFor(app)?.Schema);
    }

    [Fact]
    public void Invalid_json_gives_the_defaults_and_a_problem_with_the_position()
    {
        string path = WriteSettings("{\n  \"schemas\": ,\n}");

        CfgeditSettings settings = CfgeditSettings.Load(path);

        Assert.Equal($"settings {path}:2:14: expected a value but found ','", settings.Problem);
        Assert.Empty(settings.Picks);
        Assert.Empty(settings.Catalogs);
    }

    // The offending value is found by an anchor in the text as written (the anchor is unique there); its position is counted from that text.
    // FILE stands for a JSON string of an absolute path, which may be longer on some systems, so it is replaced before the anchor is found.
    [Theory]
    [InlineData("[]", "[]", 0, "the settings must be a JSON object")]
    [InlineData("{\"$schema\": 1}", "\"$schema\"", 0, "$schema must be a string")]
    [InlineData("{\"catalogs\": \"x\"}", "\"catalogs\"", 0, "catalogs must be an array")]
    [InlineData("{\"catalogs\": [5]}", "5", 0, "catalogs[0] must be a non-empty string")]
    [InlineData("{\"catalogs\": [\"\"]}", "\"\"", 0, "catalogs[0] must be a non-empty string")]
    [InlineData("{\"schemas\": {}}", "\"schemas\"", 0, "schemas must be an array")]
    [InlineData("{\"schemas\": [\"x\"]}", "\"x\"", 0, "schemas[0] must be an object")]
    [InlineData("{\"schemas\": [{\"schema\": null}]}", "{\"schema\"", 0, "schemas[0] needs a file")]
    [InlineData("{\"schemas\": [{\"file\": 5, \"schema\": null}]}", "\"file\"", 0, "schemas[0].file must be a non-empty string")]
    [InlineData("{\"schemas\": [{\"file\": \"\", \"schema\": null}]}", "\"file\"", 0, "schemas[0].file must be a non-empty string")]
    [InlineData("{\"schemas\": [{\"file\": \"app.json\", \"schema\": null}]}", "\"file\"", 0, "schemas[0].file must be an absolute path")]
    [InlineData("{\"schemas\": [{\"file\": FILE}]}", "{\"file\"", 0, "schemas[0] needs a schema (a path, or null)")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": 3}]}", "\"schema\"", 0, "schemas[0].schema must be a non-empty string or null")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": \"\"}]}", "\"schema\"", 0, "schemas[0].schema must be a non-empty string or null")]
    public void A_file_of_the_wrong_shape_gives_the_defaults_and_a_problem_at_the_offending_value(string template, string anchor, int offset, string message)
    {
        string text = template.Replace("FILE", Json(AbsolutePath("b.json")), StringComparison.Ordinal);
        string path = WriteSettings(text);
        int index = text.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(index >= 0 && text.IndexOf(anchor, index + 1, StringComparison.Ordinal) < 0, "the anchor must be in the text once");
        (int line, int column) = LineColumn(text, index + offset);

        CfgeditSettings settings = CfgeditSettings.Load(path);

        Assert.Equal($"settings {path}:{line}:{column}: {message}", settings.Problem);
        Assert.Empty(settings.Picks);
        Assert.Empty(settings.Catalogs);
    }

    [Fact]
    public void Unknown_top_level_members_are_ignored()
    {
        string path = WriteSettings("{ \"futureSetting\": { \"on\": true }, \"catalogs\": [] }");

        CfgeditSettings settings = CfgeditSettings.Load(path);

        Assert.Null(settings.Problem);
        Assert.Empty(settings.Catalogs);
    }

    [Fact]
    public void An_empty_file_gives_a_problem_and_no_exception()
    {
        string path = WriteSettings(string.Empty);

        CfgeditSettings settings = CfgeditSettings.Load(path);

        Assert.NotNull(settings.Problem);
        Assert.StartsWith($"settings {path}:", settings.Problem, StringComparison.Ordinal);
        Assert.Empty(settings.Picks);
    }

    // A unique file name in the temporary folder, removed by Dispose.
    private string Unique(string name)
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-settings-{Guid.NewGuid():N}-{name}");
        _files.Add(path);
        return path;
    }

    private string WriteSettings(string text)
    {
        string path = Unique("settings.json");
        File.WriteAllText(path, text);
        return path;
    }

    // A full path that is absolute on this system, under the temporary folder.
    private static string AbsolutePath(string name) => Path.Combine(Path.GetTempPath(), "cfgedit-picks", name);

    // The 1-based line and column of an index in a text whose lines end with \n.
    private static (int Line, int Column) LineColumn(string text, int index)
    {
        int line = 1;
        int lineStart = 0;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, index - lineStart + 1);
    }

    // The JSON string of a value, with the escapes of this system's paths.
    private static string Json(string value) => JsonSerializer.Serialize(value);
}
