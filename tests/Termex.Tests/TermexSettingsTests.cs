using System.Text.Json.Nodes;
using Processes.Core;
using Shared.Core;
using Shared.Tui.Files;
using Termex;

namespace Termex.Tests;

/// <summary>The settings file: what it reads, what it writes, and what it keeps of the file it did not write.</summary>
public sealed class TermexSettingsTests : IDisposable
{
    // Each test has its own folder, which is removed afterwards.
    private readonly string _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-settings-{Guid.NewGuid():N}");

    public TermexSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private string SettingsPath => System.IO.Path.Combine(_folder, "settings.json");

    private void Write(string text) => File.WriteAllText(SettingsPath, text);

    private JsonNode Read() => JsonNode.Parse(File.ReadAllText(SettingsPath))!;

    [Fact]
    public void The_formats_saved_are_the_formats_read_back()
    {
        var formats = new FileListFormats(SizeFormat.Gigabytes, "dd MMM yyyy HH:mm", ModeFormat.Numeric);
        Assert.True(TermexSettings.Load(SettingsPath).Save(formats));
        Assert.Equal(formats, TermexSettings.Load(SettingsPath).Formats);
    }

    [Fact]
    public void A_missing_file_gives_the_defaults_and_saving_the_defaults_writes_nothing()
    {
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.Equal(FileListFormats.Default, settings.Formats);
        Assert.True(settings.Save(FileListFormats.Default));
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void An_automatic_date_is_stored_by_leaving_the_member_out()
    {
        Write("{ \"browser\": { \"modified\": \"dd/MM/yyyy\" } }");
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.Equal("dd/MM/yyyy", settings.Formats.Modified);

        Assert.True(settings.Save(settings.Formats with { Modified = null }));
        Assert.False(Read()["browser"]!.AsObject().ContainsKey("modified"));
        Assert.Null(TermexSettings.Load(SettingsPath).Formats.Modified);
    }

    [Fact]
    public void A_malformed_file_gives_the_defaults_and_is_never_overwritten()
    {
        const string text = "{ \"browser\": { \"size\": ";
        Write(text);
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.Equal(FileListFormats.Default, settings.Formats);
        Assert.False(settings.Save(settings.Formats with { Mode = ModeFormat.Numeric }));
        Assert.Equal(text, File.ReadAllText(SettingsPath));
    }

    [Theory]
    [InlineData("[1, 2]")]
    [InlineData("null")]
    [InlineData("\"browser\"")]
    public void A_file_that_is_not_a_settings_object_is_never_overwritten(string text)
    {
        Write(text);
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.False(settings.Save(settings.Formats with { Size = SizeFormat.Bytes }));
        Assert.Equal(text, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void A_browser_member_that_is_not_an_object_is_never_overwritten()
    {
        const string text = "{ \"browser\": \"kb\" }";
        Write(text);
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.Equal(FileListFormats.Default, settings.Formats);
        Assert.False(settings.Save(settings.Formats with { Mode = ModeFormat.Numeric }));
        Assert.Equal(text, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Members_that_are_not_known_are_kept_when_a_choice_is_saved()
    {
        Write("{ \"theme\": \"dark\", \"browser\": { \"sort\": \"name\", \"size\": \"b\" } }");
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.Equal(SizeFormat.Bytes, settings.Formats.Size);

        Assert.True(settings.Save(settings.Formats with { Mode = ModeFormat.Numeric }));
        JsonNode root = Read();
        Assert.Equal("dark", root["theme"]!.GetValue<string>());
        Assert.Equal("name", root["browser"]!["sort"]!.GetValue<string>());
        Assert.Equal("b", root["browser"]!["size"]!.GetValue<string>());
        Assert.Equal("numeric", root["browser"]!["mode"]!.GetValue<string>());
    }

    [Fact]
    public void The_columns_of_the_processes_tab_are_saved_one_by_one_beside_what_is_there()
    {
        Write("{ \"browser\": { \"size\": \"b\" }, \"processes\": { \"other\": 1, \"columns\": { \"read\": true, \"disk\": \"no\", \"new\": true } } }");
        TermexSettings first = TermexSettings.Load(SettingsPath), second = TermexSettings.Load(SettingsPath);
        Assert.Equal([new(ProcessSort.Read, true)], first.ProcessColumns.ToArray());

        Assert.True(first.SaveProcessColumn(ProcessSort.Memory, false));
        Assert.True(second.SaveProcessColumn(ProcessSort.CpuTime, false));
        // What another instance wrote stays, and so do the formats.
        Assert.True(second.Save(second.Formats with { Mode = ModeFormat.Numeric }));

        JsonNode root = Read();
        Assert.Equal(1, root["processes"]!["other"]!.GetValue<int>());
        Assert.False(root["processes"]!["columns"]!["private"]!.GetValue<bool>());
        Assert.Equal("no", root["processes"]!["columns"]!["disk"]!.GetValue<string>());
        var read = TermexSettings.Load(SettingsPath);
        Assert.Equal(SizeFormat.Bytes, read.Formats.Size);
        Assert.Equal((true, false, false), (read.ProcessColumns[ProcessSort.Read], read.ProcessColumns[ProcessSort.Memory],
            read.ProcessColumns[ProcessSort.CpuTime]));
    }

    [Theory]
    [InlineData("{ \"processes\": 1 }")]
    [InlineData("{ \"processes\": { \"columns\": [] } }")]
    [InlineData("[1]")]
    public void A_column_is_kept_for_the_session_when_the_file_cannot_take_it(string text)
    {
        Write(text);
        TermexSettings settings = TermexSettings.Load(SettingsPath);
        Assert.False(settings.SaveProcessColumn(ProcessSort.User, false));
        Assert.False(settings.ProcessColumns[ProcessSort.User]);
        Assert.Equal(text, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Values_that_are_not_known_or_have_the_wrong_type_give_the_defaults()
    {
        Write("{ \"browser\": { \"size\": \"tb\", \"modified\": \"abc\", \"mode\": 3 } }");
        Assert.Equal(FileListFormats.Default, TermexSettings.Load(SettingsPath).Formats);

        Write("{ \"browser\": { \"size\": 5, \"modified\": \"\", \"mode\": \"octal\" } }");
        Assert.Equal(FileListFormats.Default, TermexSettings.Load(SettingsPath).Formats);
    }

    [Fact]
    public void A_known_value_is_read_whatever_its_case()
    {
        Write("{ \"browser\": { \"size\": \"MB\", \"modified\": \"HH:mm\", \"mode\": \"Numeric\" } }");
        Assert.Equal(new FileListFormats(SizeFormat.Megabytes, "HH:mm", ModeFormat.Numeric), TermexSettings.Load(SettingsPath).Formats);
    }

    [Fact]
    public void A_change_another_instance_made_to_another_member_is_kept()
    {
        TermexSettings first = TermexSettings.Load(SettingsPath);
        TermexSettings second = TermexSettings.Load(SettingsPath);
        Assert.True(second.Save(second.Formats with { Modified = "dd/MM/yyyy" }));

        Assert.True(first.Save(first.Formats with { Mode = ModeFormat.Numeric }));
        Assert.Equal(new FileListFormats(SizeFormat.Automatic, "dd/MM/yyyy", ModeFormat.Numeric), TermexSettings.Load(SettingsPath).Formats);
    }

    [Fact]
    public void Without_a_file_the_formats_last_only_for_the_instance()
    {
        TermexSettings settings = TermexSettings.Load(null);
        Assert.True(settings.Save(new FileListFormats(SizeFormat.Bytes)));
        Assert.Equal(SizeFormat.Bytes, settings.Formats.Size);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void The_file_is_beside_the_recent_files_store()
    {
        Assert.Null(TermexSettings.PathFor(null));
        Assert.Equal(SettingsPath, TermexSettings.PathFor(RecentFiles.Load(System.IO.Path.Combine(_folder, "recent.json"))));
    }
}
