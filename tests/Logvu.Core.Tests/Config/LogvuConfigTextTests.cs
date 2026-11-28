using System.Text;
using Logvu.Core.Config;

namespace Logvu.Core.Tests.Config;

/// <summary>
/// <see cref="LogvuConfigFile.Read(string, string)"/> parses the text as the file's bytes would be parsed: the same settings, and the same
/// errors from the same bytes, including a leading byte-order mark.
/// </summary>
public sealed class LogvuConfigTextTests
{
    private const string Valid = """
        {
          "logsDirectory": "Logs",
          "filePrefix": "SheetKraft",
          "fileNamePattern": "^SheetKraft(?:[0-9]+)?[.]log$",
          "recentCapacity": 500,
          "styles": { "custom": { "foreground": "red" } },
          "highlights": [ { "field": "message", "pattern": "x", "style": "custom" } ]
        }
        """;

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    [Fact]
    public async Task Text_with_a_byte_order_mark_loads_as_the_file_with_it()
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.WriteBytes("logvu.json", [.. Bom, .. Encoding.UTF8.GetBytes(Valid)]);

        LogvuConfig fromFile = await LogvuConfigFile.Read(path).ResolveAsync(CancellationToken.None);
        LogvuConfig fromText = await LogvuConfigFile.Read(path, "﻿" + Valid).ResolveAsync(CancellationToken.None);

        Assert.Equal(fromFile.ConfigPath, fromText.ConfigPath);
        Assert.Equal(fromFile.LogsDirectory, fromText.LogsDirectory);
        Assert.Equal(fromFile.FilePrefix, fromText.FilePrefix);
        Assert.Equal(fromFile.FileNamePattern.ToString(), fromText.FileNamePattern.ToString());
        Assert.Equal(fromFile.RecentCapacity, fromText.RecentCapacity);
        Assert.Equal(fromFile.Styles.Keys.Order(), fromText.Styles.Keys.Order());
        Assert.Equal(fromFile.Highlights.Count, fromText.Highlights.Count);
    }

    [Fact]
    public void Text_without_a_byte_order_mark_loads_as_the_file_without_it()
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", Valid);

        LogvuConfigFile fromFile = LogvuConfigFile.Read(path);
        LogvuConfigFile fromText = LogvuConfigFile.Read(path, Valid);

        Assert.Equal(fromFile.ConfigPath, fromText.ConfigPath);
        Assert.Equal(fromFile.HasEnvScript, fromText.HasEnvScript);
    }

    [Fact]
    public void Malformed_text_with_a_byte_order_mark_reports_the_same_position_as_the_file()
    {
        const string malformed = "{\n  \"logsDirectory\": \"Logs\"\n  \"filePrefix\": \"x\"\n}";
        using var dir = new ConfigTestDirectory();
        string path = dir.WriteBytes("logvu.json", [.. Bom, .. Encoding.UTF8.GetBytes(malformed)]);

        LogvuConfigException fromFile = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path));
        LogvuConfigException fromText = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path, "﻿" + malformed));

        Assert.Equal(fromFile.Message, fromText.Message);
        Assert.Equal(fromFile.Detail, fromText.Detail);
        Assert.Equal(fromFile.Pointer, fromText.Pointer);
    }

    [Fact]
    public void Error_with_a_byte_order_mark_has_the_same_pointer_as_the_file()
    {
        string json = Valid.Replace("\"filePrefix\": \"SheetKraft\",", "\"filePrefix\": \"\",", StringComparison.Ordinal);
        using var dir = new ConfigTestDirectory();
        string path = dir.WriteBytes("logvu.json", [.. Bom, .. Encoding.UTF8.GetBytes(json)]);

        LogvuConfigException fromFile = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path));
        LogvuConfigException fromText = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path, "﻿" + json));

        Assert.Equal(fromFile.Message, fromText.Message);
        Assert.Equal("filePrefix: must not be empty", fromText.Detail);
        Assert.Equal("/filePrefix", fromText.Pointer);
    }
}
