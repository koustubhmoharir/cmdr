using System.Text.Json.Nodes;
using Processes.Core;

namespace Smgr.Tests;

/// <summary>The settings file: what it reads, what it writes, and what it keeps of the file it did not write.</summary>
public sealed class SmgrSettingsTests : IDisposable
{
    // Each test has its own folder, which is removed afterwards.
    private readonly string _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"smgr-settings-{Guid.NewGuid():N}");

    public SmgrSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private string SettingsPath => System.IO.Path.Combine(_folder, "settings.json");

    private void Write(string text) => File.WriteAllText(SettingsPath, text);

    private JsonNode Read() => JsonNode.Parse(File.ReadAllText(SettingsPath))!;

    [Fact]
    public void The_columns_saved_are_the_columns_read_back_and_a_missing_folder_is_made()
    {
        string path = System.IO.Path.Combine(_folder, "smgr", "settings.json");
        var settings = SmgrSettings.Load(path);
        Assert.Empty(settings.ProcessColumns);
        Assert.False(File.Exists(path));

        Assert.True(settings.SaveProcessColumn(ProcessSort.Read, true));
        Assert.True(JsonNode.Parse(File.ReadAllText(path))!["processes"]!["columns"]!["read"]!.GetValue<bool>());
        Assert.Equal([new(ProcessSort.Read, true)], SmgrSettings.Load(path).ProcessColumns.ToArray());
    }

    [Fact]
    public void The_columns_of_the_processes_tab_are_saved_one_by_one_beside_what_is_there()
    {
        Write("{ \"theme\": \"dark\", \"processes\": { \"other\": 1, \"columns\": { \"read\": true, \"disk\": \"no\", \"new\": true } } }");
        SmgrSettings first = SmgrSettings.Load(SettingsPath), second = SmgrSettings.Load(SettingsPath);
        Assert.Equal([new(ProcessSort.Read, true)], first.ProcessColumns.ToArray());

        Assert.True(first.SaveProcessColumn(ProcessSort.Memory, false));
        // What another instance wrote stays.
        Assert.True(second.SaveProcessColumn(ProcessSort.CpuTime, false));

        JsonNode root = Read();
        Assert.Equal("dark", root["theme"]!.GetValue<string>());
        Assert.Equal(1, root["processes"]!["other"]!.GetValue<int>());
        Assert.False(root["processes"]!["columns"]!["private"]!.GetValue<bool>());
        Assert.Equal("no", root["processes"]!["columns"]!["disk"]!.GetValue<string>());
        Assert.True(root["processes"]!["columns"]!["new"]!.GetValue<bool>());
        var read = SmgrSettings.Load(SettingsPath);
        Assert.Equal((true, false, false), (read.ProcessColumns[ProcessSort.Read], read.ProcessColumns[ProcessSort.Memory],
            read.ProcessColumns[ProcessSort.CpuTime]));
    }

    [Theory]
    [InlineData("{ \"processes\": 1 }")]
    [InlineData("{ \"processes\": { \"columns\": [] } }")]
    [InlineData("[1]")]
    [InlineData("null")]
    [InlineData("{ \"processes\": { ")]
    public void A_column_is_kept_for_the_session_when_the_file_cannot_take_it(string text)
    {
        Write(text);
        SmgrSettings settings = SmgrSettings.Load(SettingsPath);
        Assert.Empty(settings.ProcessColumns);
        Assert.False(settings.SaveProcessColumn(ProcessSort.User, false));
        Assert.False(settings.ProcessColumns[ProcessSort.User]);
        Assert.Equal(text, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Without_a_file_the_columns_last_only_for_the_instance()
    {
        SmgrSettings settings = SmgrSettings.Load(null);
        Assert.True(settings.SaveProcessColumn(ProcessSort.User, false));
        Assert.False(settings.ProcessColumns[ProcessSort.User]);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void The_default_file_is_in_the_folder_of_the_application()
    {
        if (SmgrSettings.DefaultPath() is not { } path) return;
        Assert.Equal("settings.json", System.IO.Path.GetFileName(path));
        Assert.Equal("smgr", System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)));
    }
}
