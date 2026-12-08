using Logvu.Core.Config;
using Shared.Core;

namespace Logvu.Core.Tests.Config;

public sealed class LogvuConfigFormatVersionTests
{
    private const string Minimal = """
        "logsDirectory": "Logs",
        "filePrefix": "SheetKraft",
        "fileNamePattern": "^SheetKraft(?:[0-9]+)?[.]log$"
        """;

    [Fact]
    public void Version2_IsRefusedWithUpgradeMessage_EvenWithAnUnknownMember()
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", "{ \"version\": 2, \"bogusMember\": true, " + Minimal + " }");

        LogvuConfigException ex = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path));

        Assert.Equal("/version", ex.Pointer);
        Assert.StartsWith($"Configuration file '{path}' uses configuration format 2, but logvu ", ex.Message);
        Assert.Contains(" reads formats up to 1. Upgrade logvu to open it.", ex.Message);
        Assert.Equal(ex.Message, $"Configuration file '{path}' {ex.Detail}");
    }

    [Fact]
    public void Version1_Loads()
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", "{ \"version\": 1, " + Minimal + " }");

        LogvuConfigFile.Read(path);
    }

    [Fact]
    public void Version0_IsAnError()
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", "{ \"version\": 0, " + Minimal + " }");

        LogvuConfigException ex = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path));

        Assert.Equal("/version", ex.Pointer);
        Assert.Contains("must be 1 or more, got 0", ex.Message);
    }

    [Fact]
    public void Check_ReportsTheNewerFormat_AtVersion()
    {
        string path = Path.Combine(Path.GetTempPath(), "logvu-format-check", "logvu.json");

        IReadOnlyList<ConfigCheckProblem> problems = new LogvuConfigCheck()
            .Check(path, "{ \"version\": 2, " + Minimal + " }", CancellationToken.None);

        ConfigCheckProblem problem = Assert.Single(problems);
        Assert.Equal("/version", problem.Pointer);
        Assert.Contains("uses configuration format 2, but logvu ", problem.Message);
    }
}
