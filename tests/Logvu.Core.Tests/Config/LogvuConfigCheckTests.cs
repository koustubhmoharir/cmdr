using System.Text.Json;
using System.Text.Json.Nodes;
using Logvu.Core.Config;
using Shared.Core;

namespace Logvu.Core.Tests.Config;

public sealed class LogvuConfigCheckTests
{
    private const string Valid = """
        {
          "logsDirectory": "Logs",
          "filePrefix": "SheetKraft",
          "fileNamePattern": "^SheetKraft(?:[0-9]+)?[.]log$",
          "columns": [ "message", { "path": "level", "width": 8, "keepEnd": true } ],
          "styles": { "custom": { "foreground": "red" } },
          "highlights": [ { "field": "message", "pattern": "x", "style": "custom" } ]
        }
        """;

    private static string Quoted(string value) => JsonSerializer.Serialize(value);

    private static IReadOnlyList<ConfigCheckProblem> Check(string text, string? path = null) =>
        new LogvuConfigCheck().Check(path ?? Path.Combine(Path.GetTempPath(), "logvu-check", "logvu.json"), text, CancellationToken.None);

    [Fact]
    public void Name_is_logvu_and_SchemaId_is_the_schema_file_id()
    {
        var check = new LogvuConfigCheck();

        Assert.Equal("logvu", check.Name);
        Assert.Equal(SchemaFileId(), check.SchemaId);
        Assert.Equal(LogvuConfig.SchemaUri, check.SchemaId);
    }

    // The $id of the schema file, as the test output holds it (see LogvuConfigSchemaTests).
    private static string SchemaFileId()
    {
        JsonNode root = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "logvu-config.schema.json")))!;
        return root["$id"]!.GetValue<string>();
    }

    [Fact]
    public void Valid_text_has_no_problems()
    {
        Assert.Empty(Check(Valid));
    }

    [Fact]
    public void One_error_is_one_problem_with_its_detail_pointer_and_OnKey()
    {
        string text = Valid.Replace("\"filePrefix\": \"SheetKraft\",", "\"filePrefix\": \"\",", StringComparison.Ordinal);

        IReadOnlyList<ConfigCheckProblem> problems = Check(text);

        ConfigCheckProblem problem = Assert.Single(problems);
        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
        Assert.Equal("filePrefix: must not be empty", problem.Message);
        Assert.Equal("/filePrefix", problem.Pointer);
        Assert.False(problem.OnKey);
    }

    [Fact]
    public void A_style_name_problem_is_on_its_key()
    {
        string text = Valid.Replace("\"custom\": { \"foreground\": \"red\" }", "\"custom\": { \"foreground\": \"red\" }, \"error\": {}", StringComparison.Ordinal);

        ConfigCheckProblem problem = Assert.Single(Check(text));

        Assert.Equal("styles.error: 'error' is a built-in style name", problem.Message);
        Assert.Equal("/styles/error", problem.Pointer);
        Assert.True(problem.OnKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("5")]
    [InlineData("{\"logsDirectory\":")]
    [InlineData("﻿")]
    [InlineData("﻿﻿{}")]
    [InlineData("\0")]
    [InlineData("ÿþ")]
    [InlineData("{\"logsDirectory\": 5}")]
    [InlineData("{\"styles\": {\"\": 1}}")]
    [InlineData("{\"columns\": [{\"path\": \"x\", \"keepEnd\": \"no\"}]}")]
    [InlineData("{\"bogus\": 1}")]
    public void Garbage_or_invalid_text_is_one_problem_and_no_exception(string text)
    {
        IReadOnlyList<ConfigCheckProblem> problems = Check(text);

        ConfigCheckProblem problem = Assert.Single(problems);
        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
        Assert.False(string.IsNullOrEmpty(problem.Message));
    }

    [Fact]
    public void Deeply_nested_text_is_one_problem_and_no_exception()
    {
        string text = new string('[', 10000) + new string(']', 10000);

        ConfigCheckProblem problem = Assert.Single(Check(text));

        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
    }

    [Fact]
    public void Invalid_path_is_one_problem_about_the_whole_document()
    {
        ConfigCheckProblem problem = Assert.Single(Check(Valid, path: "bad\0path.json"));

        Assert.StartsWith("Invalid configuration path 'bad", problem.Message, StringComparison.Ordinal);
        Assert.Null(problem.Pointer);
        Assert.False(problem.OnKey);
    }

    [Fact]
    public void Cancelled_check_throws_OperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => new LogvuConfigCheck().Check("logvu.json", Valid, cts.Token));
    }

    [Fact]
    public async Task Check_never_runs_the_envScript()
    {
        using var dir = new ConfigTestDirectory();
        string marker = dir.Full("ran.marker");
        string text = EnvScriptText(marker);
        string path = dir.Full("logvu.json");

        IReadOnlyList<ConfigCheckProblem> problems = new LogvuConfigCheck().Check(path, text, CancellationToken.None);

        Assert.Empty(problems);
        Assert.False(File.Exists(marker), "The check ran the envScript.");

        // The same text does run its script when it is resolved, so the marker shows the script's effect. The script prints no JSON
        // object, so resolving then fails; that failure is expected here, the script having run is what matters.
        LogvuConfigFile file = LogvuConfigFile.Read(path, text);
        await Assert.ThrowsAsync<LogvuConfigException>(() => file.ResolveAsync(CancellationToken.None));
        Assert.True(File.Exists(marker), "Resolving the file did not run the envScript, so the check above proves nothing.");
    }

    [Fact]
    public void Valid_envScript_is_not_a_problem()
    {
        using var dir = new ConfigTestDirectory();

        Assert.Empty(Check(EnvScriptText(dir.Full("ran.marker"))));
    }

    // A document whose envScript creates the marker file when it runs.
    private static string EnvScriptText(string marker)
    {
        (string program, string[] args) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "echo x > \"" + marker + "\"" })
            : ("/bin/sh", new[] { "-c", "touch \"" + marker + "\"" });
        string argsJson = string.Join(", ", args.Select(Quoted));
        return "{ \"logsDirectory\": \"Logs\", \"filePrefix\": \"SheetKraft\", \"fileNamePattern\": \"^SheetKraft[.]log$\", "
            + "\"envScript\": { \"program\": " + Quoted(program) + ", \"args\": [" + argsJson + "] } }";
    }
}
