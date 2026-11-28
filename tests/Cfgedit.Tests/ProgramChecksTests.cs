using Cfgedit;
using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tests;

/// <summary>
/// <c>--check</c> with the application checks of cmdr and logvu: their problems print in the same format as the schema's, at the place they are about,
/// and the exit code counts their errors. No window runs.
/// </summary>
public sealed class ProgramChecksTests : IDisposable
{
    private const string CmdrSchema = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json";
    private const string LogvuSchema = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/logvu-config.schema.json";

    private readonly List<string> _files = [];

    [Fact]
    public void Check_of_a_cmdr_file_with_two_groups_of_one_name_prints_the_check_problem_at_the_second_name_and_returns_1()
    {
        string path = TempFile("cmdr.json", "{\n  \"$schema\": \"" + CmdrSchema + "\",\n  \"groups\": [\n    { \"name\": \"one\" },\n    { \"name\": \"one\" }\n  ]\n}");

        (int code, string stdout, string stderr) = Check(path);

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains($"{path}:5:15: error: cmdr: Duplicate group name 'one' ", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_of_a_logvu_file_with_an_unknown_time_zone_prints_one_logvu_error_at_the_time_zone_and_returns_1()
    {
        string path = TempFile(
            "logvu.json",
            "{\n  \"$schema\": \"" + LogvuSchema + "\",\n  \"logsDirectory\": \"logs\",\n  \"filePrefix\": \"app\",\n  \"fileNamePattern\": \"yyyy\",\n  \"timeZone\": \"Not/AZone\"\n}");

        (int code, string stdout, string stderr) = Check(path);

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, stdout);
        string logvu = string.Join('\n', stderr.Split('\n').Where(line => line.Contains("logvu:", StringComparison.Ordinal)));
        Assert.Equal($"{path}:6:15: error: logvu: timeZone: unknown time zone 'Not/AZone'", logvu.TrimEnd('\r'));
    }

    [Fact]
    public void Check_of_a_valid_cmdr_file_prints_no_cmdr_line()
    {
        string path = TempFile("valid.json", "{\n  \"$schema\": \"" + CmdrSchema + "\",\n  \"groups\": [\n    { \"name\": \"one\" },\n    { \"name\": \"two\" }\n  ]\n}");

        (int code, _, string stderr) = Check(path);

        Assert.Equal(0, code);
        Assert.DoesNotContain("cmdr:", stderr, StringComparison.Ordinal);
    }

    // Runs --check with the checks of the program and the embedded schemas (no cache, no network); the settings are the defaults.
    private (int Code, string Stdout, string Stderr) Check(string path)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = Program.Run(
            ["--check", path],
            stdout,
            stderr,
            _ => throw new InvalidOperationException("no picker in --check"),
            (_, _, _) => throw new InvalidOperationException("no window in --check"),
            () => null,
            loadSettings: () => CfgeditSettings.Defaults(),
            loadCache: () => null);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private string TempFile(string name, string content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-checks-{Guid.NewGuid():N}-{name}");
        File.WriteAllText(path, content);
        _files.Add(path);
        return path;
    }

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
}
