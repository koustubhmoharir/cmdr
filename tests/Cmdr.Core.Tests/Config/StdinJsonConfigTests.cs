using System.Text;
using System.Text.Json.Nodes;
using Cmdr.Core.Config;
using Shared.Core;
using Shared.Processes;

namespace Cmdr.Core.Tests.Config;

/// <summary>The <c>stdinJson</c> member of a command, and the input entries (<c>input:NAME</c>) of <c>secret</c> lists (format 3).</summary>
public class StdinJsonConfigTests
{
    private static GroupSpec Group(string name, params ItemSpec[] items) => new() { Name = name, Items = items.ToList() };

    private static CommandSpec Command(string name, Dictionary<string, string>? stdinJson) =>
        new() { Name = name, Program = "tool", StdinJson = stdinJson };

    private static CmdrConfig WithCommand(CommandSpec command) => new() { Version = 3, Groups = { Group("g", command) } };

    private static void Write(TempDir dir, string relativePath, string text)
    {
        string path = dir.File(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void StdinJson_RoundTripsThroughTheFile()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        var config = WithCommand(Command("c", new Dictionary<string, string> { ["token"] = "${input:x}", ["home"] = "${env:HOME}" }));

        ConfigStore.Save(config, path);
        CmdrConfig loaded = ConfigStore.Load(path);

        CommandSpec command = (CommandSpec)loaded.Groups[0].Items[0];
        Assert.Equal(new[] { "token", "home" }, command.StdinJson!.Keys.ToArray());
        Assert.Equal("${input:x}", command.StdinJson["token"]);
        Assert.Equal("${env:HOME}", command.StdinJson["home"]);
        Assert.Equal(3, loaded.Version);
        Assert.Empty(loaded.Validate());
    }

    [Fact]
    public void StdinJson_IsOmittedWhenNull()
    {
        var config = WithCommand(Command("c", null));

        string text = Encoding.UTF8.GetString(ConfigStore.Serialize(config));

        Assert.DoesNotContain("stdinJson", text);
    }

    [Fact]
    public void StdinJson_IsWrittenAsAnObjectOfStrings()
    {
        var config = WithCommand(Command("c", new Dictionary<string, string> { ["a"] = "1" }));

        JsonObject command = JsonNode.Parse(ConfigStore.Serialize(config))!["groups"]![0]!["items"]![0]!.AsObject();

        Assert.Equal("1", command["stdinJson"]!["a"]!.GetValue<string>());
    }

    [Fact]
    public void Clone_CopiesTheDictionary()
    {
        var original = Command("c", new Dictionary<string, string> { ["a"] = "1" });

        CommandSpec copy = original.Clone();
        copy.StdinJson!["a"] = "2";
        copy.StdinJson["b"] = "3";

        Assert.Equal(new Dictionary<string, string> { ["a"] = "1" }, original.StdinJson);
        Assert.Equal(new Dictionary<string, string> { ["a"] = "2", ["b"] = "3" }, copy.StdinJson);
    }

    [Fact]
    public void Clone_KeepsNull()
    {
        Assert.Null(Command("c", null).Clone().StdinJson);
    }

    [Fact]
    public void Validate_ValidPlaceholders_HasNoProblem()
    {
        var config = WithCommand(Command("c", new Dictionary<string, string> { ["a"] = "${input:x?} ${env:HOME} $${" }));

        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void Validate_MalformedPlaceholder_PointsAtTheValue()
    {
        var config = WithCommand(Command("c", new Dictionary<string, string> { ["k"] = "${input:a b}" }));

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("Group 'g' › command 'c': stdinJson 'k': malformed placeholder '${input:a b}'", problem.Message);
        Assert.Equal("/groups/0/items/0/stdinJson/k", problem.Pointer);
    }

    [Fact]
    public void Validate_UnknownPlaceholder_IsReported()
    {
        var config = WithCommand(Command("c", new Dictionary<string, string> { ["k"] = "${HOME}" }));

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.StartsWith("Group 'g' › command 'c': stdinJson 'k': unknown placeholder '${HOME}'", problem.Message);
    }

    [Fact]
    public void Validate_StopInput_IsRefused_PointsAtTheMember()
    {
        var command = Command("c", new Dictionary<string, string> { ["k"] = "v" });
        command.Stop = new StopSpec { Method = StopMethod.Input, Input = "q" };

        ConfigCheckProblem problem = Assert.Single(WithCommand(command).ValidateProblems());

        Assert.Equal("Group 'g' › command 'c': stdinJson cannot be used with the stop method 'input', which writes to stdin.", problem.Message);
        Assert.Equal("/groups/0/items/0/stdinJson", problem.Pointer);
    }

    [Fact]
    public void Validate_ConsoleStdin_IsRefused_PointsAtTheMember()
    {
        var command = Command("c", new Dictionary<string, string> { ["k"] = "v" });
        command.Stdin = StdinMode.Console;

        ConfigCheckProblem problem = Assert.Single(WithCommand(command).ValidateProblems());

        Assert.Equal("Group 'g' › command 'c': stdinJson needs stdin 'pipe'.", problem.Message);
        Assert.Equal("/groups/0/items/0/stdinJson", problem.Pointer);
    }

    [Fact]
    public void Load_NullValue_IsAConfigError_PointingAtTheValue()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 3, "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "stdinJson": { "k": null } } ] } ] }""");

        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(dir.File("cmdr.json")));

        Assert.Equal("/groups/0/items/0/stdinJson/k", ex.Pointer);
        Assert.Contains("must be a string, not null", ex.Detail);
    }

    [Fact]
    public void Secret_InputEntries_AreValid()
    {
        var command = Command("c", null);
        command.Secret = new() { "input:w" };
        var config = new CmdrConfig
        {
            Version = 3,
            Secret = new() { "input:x", "TOKEN" },
            Groups = { new GroupSpec { Name = "g", Secret = new() { "input:y.z-1_a" }, Items = { command } } },
        };

        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void Secret_InvalidInputName_IsReportedAtTheEntry()
    {
        var config = new CmdrConfig { Version = 3, Secret = new() { "TOKEN", "input:a b", "input:" } };

        List<ConfigCheckProblem> problems = config.ValidateProblems().ToList();

        Assert.Equal(2, problems.Count);
        Assert.Equal("secret: name 'input:a b' is not a valid input name.", problems[0].Message);
        Assert.Equal("/secret/1", problems[0].Pointer);
        Assert.Equal("secret: name 'input:' is not a valid input name.", problems[1].Message);
        Assert.Equal("/secret/2", problems[1].Pointer);
    }

    [Fact]
    public void Secret_DuplicateInputEntries_AreReportedAtTheSecondOccurrence()
    {
        var config = new CmdrConfig { Version = 3, Secret = new() { "input:x", "input:x" } };

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("secret: duplicate name 'input:x' (#1, #2).", problem.Message);
        Assert.Equal("/secret/1", problem.Pointer);
    }

    [Fact]
    public void Secret_InputEntry_InCommand_NeedsNoOtherChange_WhenVersion3()
    {
        var command = Command("c", null);
        command.Secret = new() { "input:x" };

        Assert.Empty(WithCommand(command).ValidateProblems());
    }

    [Fact]
    public void Secret_InputEntry_RoundTripsAndKeepsVersion3()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        var config = new CmdrConfig { Secret = new() { "input:x" }, Groups = { Group("g") } };

        ConfigStore.Save(config, path);
        CmdrConfig loaded = ConfigStore.Load(path);

        Assert.Equal(new[] { "input:x" }, loaded.Secret);
        Assert.Equal(3, loaded.Version);
    }

    [Fact]
    public void SecretEntries_SplitInputsFromEnvironmentNames()
    {
        Assert.True(SecretEntries.IsInput("input:x"));
        Assert.False(SecretEntries.IsInput("TOKEN"));
        Assert.False(SecretEntries.IsInput(null));
        Assert.Equal("x", SecretEntries.InputName("input:x"));
        Assert.Equal(new[] { "TOKEN" }, SecretEntries.EnvNames(new[] { "input:x", "TOKEN" }));
    }

    [Fact]
    public void Placeholders_IsInputName_FollowsTheInputSyntax()
    {
        Assert.True(Placeholders.IsInputName("a.b-c_1"));
        Assert.False(Placeholders.IsInputName(""));
        Assert.False(Placeholders.IsInputName("a b"));
        Assert.False(Placeholders.IsInputName("a?"));
    }
}
