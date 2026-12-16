using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Cfgedit.Core.Schema;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The settings writes (<see cref="CfgeditSettings.SetPick(string, string?)"/>, <see cref="CfgeditSettings.RemovePick"/>,
/// <see cref="CfgeditSettings.AddRecentSchema"/>): the exact text of the file after each, the comments and layout that survive, the refusal of a
/// file that is not settings, the change another instance made, and the read-back. The expected texts are written out here, not produced by the
/// code under test.
/// </summary>
public sealed class CfgeditSettingsWriteTests : IDisposable
{
    private const string SchemaId = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-settings-write-{Guid.NewGuid():N}");

    public CfgeditSettingsWriteTests()
    {
        Directory.CreateDirectory(_folder);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            if (!OperatingSystem.IsWindows())
            {
                // The read-only tests take the write bits away: they are put back so that the folder can be removed.
                File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                foreach (string file in Directory.EnumerateFiles(_folder))
                {
                    File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }

            Directory.Delete(_folder, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    private string DocumentA => Path.Combine(_folder, "app.json");

    private string DocumentB => Path.Combine(_folder, "other.json");

    private string SchemaA => Path.Combine(_folder, "app.schema.json");

    // A JSON string of a value, as the file holds it (quotes and escapes as serialised).
    private static string Json(string value) => JsonSerializer.Serialize(value);

    private void Write(string text) => File.WriteAllText(SettingsPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private string Read() => File.ReadAllText(SettingsPath);

    [Fact]
    public void Setting_a_pick_in_a_missing_file_creates_the_file_with_the_schema_reference_and_the_entry()
    {
        CfgeditSettings settings = CfgeditSettings.Load(SettingsPath);

        string? error = settings.SetPick(DocumentA, SchemaA);

        Assert.True(error is null, error);
        string expected = "{\n"
            + $"  \"$schema\": \"{SchemaId}\",\n"
            + "  \"schemas\": [\n"
            + "    {\n"
            + $"      \"file\": {Json(DocumentA)},\n"
            + $"      \"schema\": {Json(SchemaA)}\n"
            + "    }\n"
            + "  ]\n"
            + "}\n";
        Assert.Equal(expected, Read());
        SchemaPick pick = Assert.Single(CfgeditSettings.Load(SettingsPath).Picks);
        Assert.Equal(new SchemaPick(DocumentA, SchemaA), pick);
    }

    [Fact]
    public void Setting_a_pick_keeps_the_comments_and_the_other_entries_of_the_file()
    {
        Write(
            "// cfgedit settings, kept by hand\n"
            + "{\n"
            + $"  \"$schema\": \"{SchemaId}\", // the settings schema\n"
            + "  \"schemas\": [\n"
            + $"    {{ \"file\": {Json(DocumentB)}, \"schema\": null }} // keep this one\n"
            + "  ],\n"
            + "  /* the catalogs come next */\n"
            + "  \"catalogs\": [\"/abs/catalog.json\"]\n"
            + "}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA, SchemaA);

        Assert.True(error is null, error);
        string expected = "// cfgedit settings, kept by hand\n"
            + "{\n"
            + $"  \"$schema\": \"{SchemaId}\", // the settings schema\n"
            + "  \"schemas\": [\n"
            + $"    {{ \"file\": {Json(DocumentB)}, \"schema\": null }}, // keep this one\n"
            + $"    {{\n      \"file\": {Json(DocumentA)},\n      \"schema\": {Json(SchemaA)}\n    }}\n"
            + "  ],\n"
            + "  /* the catalogs come next */\n"
            + "  \"catalogs\": [\"/abs/catalog.json\"]\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void Setting_a_pick_replaces_the_schema_of_the_entry_for_the_file_in_place()
    {
        Write(
            "{\n"
            + "  // the first pick\n"
            + "  \"schemas\": [\n"
            + $"    {{ \"file\": {Json(DocumentA)}, \"schema\": null }},\n"
            + $"    {{ \"file\": {Json(DocumentB)}, \"schema\": {Json("/abs/b.schema.json")} }}\n"
            + "  ]\n"
            + "}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA, SchemaA);

        Assert.True(error is null, error);
        string expected = "{\n"
            + "  // the first pick\n"
            + "  \"schemas\": [\n"
            + $"    {{ \"file\": {Json(DocumentA)}, \"schema\": {Json(SchemaA)} }},\n"
            + $"    {{ \"file\": {Json(DocumentB)}, \"schema\": {Json("/abs/b.schema.json")} }}\n"
            + "  ]\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void Setting_None_writes_a_null_schema_for_the_file()
    {
        Write("{\n  \"schemas\": []\n}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA, null);

        Assert.True(error is null, error);
        SchemaPick pick = Assert.Single(CfgeditSettings.Load(SettingsPath).Picks);
        Assert.Equal(new SchemaPick(DocumentA, null), pick);
    }

    [Fact]
    public void Removing_a_pick_deletes_its_entry_and_keeps_the_comments()
    {
        Write(
            "{\n"
            + "  \"schemas\": [\n"
            + $"    {{ \"file\": {Json(DocumentA)}, \"schema\": null }}, // gone\n"
            + $"    {{ \"file\": {Json(DocumentB)}, \"schema\": null }} // stays\n"
            + "  ] // end of picks\n"
            + "}\n");

        string? error = CfgeditSettings.Load(SettingsPath).RemovePick(DocumentA);

        Assert.True(error is null, error);
        string expected = "{\n"
            + "  \"schemas\": [\n"
            + $"    {{ \"file\": {Json(DocumentB)}, \"schema\": null }} // stays\n"
            + "  ] // end of picks\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void Removing_a_pick_the_file_does_not_have_writes_nothing()
    {
        string text = "{\n  // untouched\n  \"schemas\": []\n}\n";
        Write(text);
        DateTime written = File.GetLastWriteTimeUtc(SettingsPath);

        string? error = CfgeditSettings.Load(SettingsPath).RemovePick(DocumentA);

        Assert.True(error is null, error);
        Assert.Equal(text, Read());
        Assert.Equal(written, File.GetLastWriteTimeUtc(SettingsPath));
    }

    [Fact]
    public void A_pick_that_is_already_stored_writes_nothing()
    {
        string text = "{\n  \"schemas\": [{ \"file\": " + Json(DocumentA) + ", \"schema\": " + Json(SchemaA) + " }]\n}\n";
        Write(text);

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA, SchemaA);

        Assert.True(error is null, error);
        Assert.Equal(text, Read());
    }

    [SkippableFact]
    public void A_path_that_names_the_same_file_in_other_letter_case_replaces_its_entry_where_the_platform_compares_case_insensitively()
    {
        Skip.IfNot(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Names are case-sensitive on this system.");
        Write("{\n  \"schemas\": [{ \"file\": " + Json(DocumentA) + ", \"schema\": null }]\n}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA.ToUpperInvariant(), SchemaA);

        Assert.True(error is null, error);
        SchemaPick pick = Assert.Single(CfgeditSettings.Load(SettingsPath).Picks);
        Assert.Equal(new SchemaPick(DocumentA, SchemaA), pick);
    }

    [Fact]
    public void Recent_schemas_go_into_a_new_file_as_a_list_with_the_schema_reference()
    {
        string? error = CfgeditSettings.Load(SettingsPath).AddRecentSchema(SchemaA);

        Assert.True(error is null, error);
        string expected = "{\n"
            + $"  \"$schema\": \"{SchemaId}\",\n"
            + "  \"recentSchemas\": [\n"
            + $"    {Json(SchemaA)}\n"
            + "  ]\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void A_recent_schema_is_added_first_and_an_existing_one_moves_to_the_front()
    {
        Write(
            "{\n"
            + "  \"recentSchemas\": [\n"
            + $"    \"https://example.test/one.json\", // older\n"
            + $"    {Json(SchemaA)},\n"
            + $"    \"https://example.test/two.json\"\n"
            + "  ]\n"
            + "}\n");

        Assert.Null(CfgeditSettings.Load(SettingsPath).AddRecentSchema("https://example.test/two.json"));

        string expected = "{\n"
            + "  \"recentSchemas\": [\n"
            + "    \"https://example.test/two.json\",\n"
            + "    \"https://example.test/one.json\", // older\n"
            + $"    {Json(SchemaA)}\n"
            + "  ]\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void Recent_schemas_are_cut_to_ten_and_the_oldest_goes()
    {
        var items = Enumerable.Range(1, 10).Select(index => $"    \"https://example.test/{index}.json\"").ToArray();
        Write("{\n  \"recentSchemas\": [\n" + string.Join(",\n", items) + "\n  ]\n}\n");

        Assert.Null(CfgeditSettings.Load(SettingsPath).AddRecentSchema("https://example.test/new.json"));

        var kept = CfgeditSettings.Load(SettingsPath).RecentSchemas;
        Assert.Equal(10, kept.Count);
        Assert.Equal("https://example.test/new.json", kept[0]);
        Assert.Equal("https://example.test/9.json", kept[9]);
        Assert.DoesNotContain("https://example.test/10.json", kept);
    }

    [Fact]
    public void The_recent_list_is_the_same_in_the_file_and_in_memory()
    {
        var settings = CfgeditSettings.Defaults(SettingsPath);
        var entries = new[] { "https://example.test/a.json", "https://example.test/b.json" };
        foreach (string entry in entries)
        {
            Assert.Null(CfgeditSettings.Load(SettingsPath).AddRecentSchema(entry));
            settings = settings.WithRecentSchema(entry);
        }

        Assert.Equal(settings.RecentSchemas, CfgeditSettings.Load(SettingsPath).RecentSchemas);
        Assert.Equal(new[] { "https://example.test/b.json", "https://example.test/a.json" }, settings.RecentSchemas);
    }

    [Fact]
    public void A_file_that_does_not_parse_is_not_overwritten_and_the_write_says_why()
    {
        const string text = "{ \"schemas\": [ \n";
        Write(text);

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA, SchemaA);

        Assert.NotNull(error);
        Assert.StartsWith("settings not saved: ", error, StringComparison.Ordinal);
        Assert.Equal(text, Read());
    }

    [Theory]
    [InlineData("[1, 2]")]
    [InlineData("{ \"schemas\": 5 }")]
    [InlineData("{ \"schemas\": [\"x\"] }")]
    [InlineData("{ \"recentSchemas\": \"x\" }")]
    [InlineData("{ \"recentSchemas\": [1] }")]
    public void A_file_with_the_wrong_shape_is_not_overwritten_by_any_write(string text)
    {
        Write(text);
        CfgeditSettings settings = CfgeditSettings.Load(SettingsPath);

        Assert.NotNull(settings.Problem);
        Assert.NotNull(settings.SetPick(DocumentA, SchemaA));
        Assert.NotNull(settings.RemovePick(DocumentA));
        Assert.NotNull(settings.AddRecentSchema(SchemaA));
        Assert.Equal(text, Read());
    }

    [Fact]
    public void A_change_another_instance_made_after_this_one_was_read_is_kept()
    {
        Write("{\n  \"schemas\": []\n}\n");
        CfgeditSettings first = CfgeditSettings.Load(SettingsPath);
        Assert.Null(CfgeditSettings.Load(SettingsPath).SetPick(DocumentB, null));

        string? error = first.SetPick(DocumentA, SchemaA);

        Assert.True(error is null, error);
        var picks = CfgeditSettings.Load(SettingsPath).Picks;
        Assert.Equal(2, picks.Count);
        Assert.Contains(new SchemaPick(DocumentB, null), picks);
        Assert.Contains(new SchemaPick(DocumentA, SchemaA), picks);
    }

    [Fact]
    public void The_write_fails_when_the_file_is_not_the_one_that_was_written()
    {
        Write("{}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(
            DocumentA,
            SchemaA,
            beforeReadBack: path => File.WriteAllText(path, "{ \"changed\": true }\n"));

        Assert.Equal("settings not saved: the saved settings file does not match what was written", error);
    }

    [Fact]
    public void A_write_without_a_settings_location_says_so()
    {
        Assert.Equal(
            "there is no settings location, so the settings cannot be saved",
            CfgeditSettings.Defaults().SetPick(DocumentA, SchemaA));
    }

    [SkippableFact]
    [UnsupportedOSPlatform("windows")]
    public void A_settings_file_that_cannot_be_written_gives_a_message_and_no_exception()
    {
        Skip.IfNot(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The read-only modes are Unix modes.");
        Write("{\n  \"schemas\": []\n}\n");
        File.SetUnixFileMode(SettingsPath, UnixFileMode.UserRead);
        File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Skip.If(CanWriteReadOnly(SettingsPath), "This process can write read-only files (it runs as root).");

        string? error = CfgeditSettings.Load(SettingsPath).SetPick(DocumentA, SchemaA);

        Assert.NotNull(error);
        Assert.StartsWith("settings not saved: ", error, StringComparison.Ordinal);
    }

    // Whether a write to a read-only file succeeds, which only root can do: the test then has nothing to show.
    private static bool CanWriteReadOnly(string path)
    {
        try
        {
            using (File.Open(path, FileMode.Append, FileAccess.Write))
            {
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    [Fact]
    public void The_in_memory_pick_changes_are_the_ones_the_file_would_have()
    {
        var settings = CfgeditSettings.Defaults(SettingsPath)
            .WithPick(DocumentA, SchemaA)
            .WithPick(DocumentB, null)
            .WithPick(DocumentA, null);

        Assert.Equal(
            new[] { new SchemaPick(DocumentA, null), new SchemaPick(DocumentB, null) },
            settings.Picks);

        Assert.Equal(
            new[] { new SchemaPick(DocumentB, null) },
            settings.WithoutPick(DocumentA).Picks);
    }
}
