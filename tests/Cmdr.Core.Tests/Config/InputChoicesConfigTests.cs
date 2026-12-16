using System.Text;
using System.Text.Json;
using Cmdr.Core.Config;
using Shared.Core;

namespace Cmdr.Core.Tests.Config;

/// <summary>The <c>inputChoices</c> member of a file, a group and a command (format 4): the round trip, the copies and the validation.</summary>
public class InputChoicesConfigTests
{
    private static InputChoicesSpec Program(string program, params string[] args) => new() { Program = program, Args = args.ToList() };

    private static Dictionary<string, InputChoicesSpec> Choices(string name, InputChoicesSpec spec) => new() { [name] = spec };

    private static GroupSpec Group(string name, Dictionary<string, InputChoicesSpec>? choices, params ItemSpec[] items) =>
        new() { Name = name, InputChoices = choices, Items = items.ToList() };

    private static CommandSpec Command(string name, Dictionary<string, InputChoicesSpec>? choices) =>
        new() { Name = name, Program = "tool", InputChoices = choices };

    // A file of format 4 with one top-level choice, the given name and program.
    private static CmdrConfig TopLevel(InputChoicesSpec spec, string name = "x") =>
        new() { Version = 4, InputChoices = Choices(name, spec), Groups = { Group("g", null) } };

    // A file of format 4 with one choice on its only command, in a group "g".
    private static CmdrConfig OnCommand(InputChoicesSpec spec, string name = "x") =>
        new() { Version = 4, Groups = { Group("g", null, Command("c", Choices(name, spec))) } };

    private static void Write(TempDir dir, string relativePath, string text)
    {
        string path = dir.File(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void RoundTrips_AtTheTopGroupAndCommand()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        var config = new CmdrConfig
        {
            InputChoices = Choices("top", Program("top-list")),
            Groups =
            {
                Group(
                    "g",
                    Choices("mid", new InputChoicesSpec { Program = "mid-list", Args = new List<string> { "-a" }, Cwd = "sub", TimeoutSeconds = 5 }),
                    Command("c", Choices("cmd", Program("cmd-list", "${env:HOME}")))),
            },
        };

        ConfigStore.Save(config, path);
        CmdrConfig loaded = ConfigStore.Load(path);

        Assert.Equal(4, loaded.Version);
        Assert.Equal("top-list", loaded.InputChoices!["top"].Program);
        InputChoicesSpec mid = loaded.Groups[0].InputChoices!["mid"];
        Assert.Equal("mid-list", mid.Program);
        Assert.Equal(new[] { "-a" }, mid.Args);
        Assert.Equal("sub", mid.Cwd);
        Assert.Equal(5, mid.TimeoutSeconds);
        var command = (CommandSpec)loaded.Groups[0].Items[0];
        Assert.Equal("cmd-list", command.InputChoices!["cmd"].Program);
        Assert.Equal(new[] { "${env:HOME}" }, command.InputChoices["cmd"].Args);
        Assert.Empty(loaded.ValidateProblems());
        Assert.Contains("\"inputChoices\"", File.ReadAllText(path));
    }

    [Fact]
    public void Serialize_OmitsInputChoices_WhenNone()
    {
        string text = Encoding.UTF8.GetString(ConfigStore.Serialize(new CmdrConfig { Groups = { Group("g", null, Command("c", null)) } }));

        Assert.DoesNotContain("inputChoices", text);
    }

    [Fact]
    public void Clone_CopiesTheChoicesDeeply()
    {
        var group = Group("g", Choices("x", Program("list")), Command("c", Choices("y", Program("other"))));

        GroupSpec copy = group.Clone();
        copy.InputChoices!["x"].Args.Add("more");
        copy.InputChoices.Remove("x");
        ((CommandSpec)copy.Items[0]).InputChoices!["y"].Program = "changed";

        Assert.Empty(group.InputChoices!["x"].Args);
        Assert.Single(group.InputChoices);
        Assert.Equal("other", ((CommandSpec)group.Items[0]).InputChoices!["y"].Program);
    }

    [Fact]
    public void Validation_AcceptsEnvironmentPlaceholdersInArgs()
    {
        CmdrConfig config = TopLevel(Program("list", "${env:HOME}", "${configDir}", "$${literal"));

        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void Validation_InvalidInputName_PointsAtTheKey()
    {
        ConfigCheckProblem problem = Assert.Single(TopLevel(Program("list"), name: "bad name").ValidateProblems());

        Assert.Equal("Top level: inputChoices 'bad name' is not a valid input name.", problem.Message);
        Assert.Equal("/inputChoices/bad name", problem.Pointer);
        Assert.True(problem.OnKey);
    }

    [Fact]
    public void Validation_BlankProgram_PointsAtTheProgram()
    {
        ConfigCheckProblem problem = Assert.Single(TopLevel(new InputChoicesSpec { Program = " " }).ValidateProblems());

        Assert.Equal("Top level: inputChoices 'x': program must not be blank.", problem.Message);
        Assert.Equal("/inputChoices/x/program", problem.Pointer);
    }

    [Fact]
    public void Validation_NulInProgram_IsRefused()
    {
        ConfigCheckProblem problem = Assert.Single(TopLevel(new InputChoicesSpec { Program = "a\0b" }).ValidateProblems());

        Assert.Equal("Top level: inputChoices 'x': program contains a NUL character.", problem.Message);
        Assert.Equal("/inputChoices/x/program", problem.Pointer);
    }

    [Fact]
    public void Validation_NulInAnArgument_PointsAtTheArgument()
    {
        ConfigCheckProblem problem = Assert.Single(TopLevel(Program("list", "a\0")).ValidateProblems());

        Assert.Equal("Top level: inputChoices 'x': argument 1 contains a NUL character.", problem.Message);
        Assert.Equal("/inputChoices/x/args/0", problem.Pointer);
    }

    [Fact]
    public void Validation_InputInArgs_IsRefused_AtAGroup()
    {
        var config = new CmdrConfig { Version = 4, Groups = { Group("g", Choices("x", Program("list", "${input:y}"))) } };

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("Group 'g': inputChoices 'x': args cannot use inputs.", problem.Message);
        Assert.Equal("/groups/0/inputChoices/x/args", problem.Pointer);
    }

    [Fact]
    public void Validation_MalformedPlaceholderInArgs_AtACommand_NamesTheCommand()
    {
        var config = new CmdrConfig { Version = 4, Groups = { Group("g", null, Command("c", Choices("x", Program("list", "${a:b}")))) } };

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("Group 'g' › command 'c': inputChoices 'x': argument 1: malformed placeholder '${a:b}'", problem.Message);
        Assert.Equal("/groups/0/items/0/inputChoices/x/args/0", problem.Pointer);
    }

    [Fact]
    public void Validation_InputInCwd_IsRefused()
    {
        var spec = new InputChoicesSpec { Program = "list", Cwd = "${input:y}" };

        ConfigCheckProblem problem = Assert.Single(TopLevel(spec).ValidateProblems());

        Assert.Equal("Top level: inputChoices 'x': cwd: ${input:y} is not allowed in cwd", problem.Message);
        Assert.Equal("/inputChoices/x/cwd", problem.Pointer);
    }

    [Fact]
    public void Validation_BuiltInCwdPlaceholder_IsRefused()
    {
        var spec = new InputChoicesSpec { Program = "list", Cwd = "${cwd}/sub" };

        ConfigCheckProblem problem = Assert.Single(TopLevel(spec).ValidateProblems());

        Assert.Equal("Top level: inputChoices 'x': cwd: ${cwd} is not allowed in cwd", problem.Message);
        Assert.Equal("/inputChoices/x/cwd", problem.Pointer);
    }

    [Fact]
    public void Validation_TimeoutNotPositive_PointsAtTheTimeout()
    {
        var spec = new InputChoicesSpec { Program = "list", TimeoutSeconds = 0 };

        ConfigCheckProblem problem = Assert.Single(OnCommand(spec).ValidateProblems());

        Assert.Equal("Group 'g' › command 'c': inputChoices 'x': timeoutSeconds must be greater than 0 (got 0).", problem.Message);
        Assert.Equal("/groups/0/items/0/inputChoices/x/timeoutSeconds", problem.Pointer);
    }

    [Fact]
    public void Load_NullEntry_IsRefused_AtItsKey()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "x": null } }""");

        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(dir.File("cmdr.json")));

        Assert.Equal("/inputChoices/x", ex.Pointer);
        Assert.Equal("inputChoices.x must be an object, not null.", ex.Detail);
    }

    [Fact]
    public void Load_NullArgs_BecomeNone()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "x": { "program": "p", "args": null } } }""");

        CmdrConfig loaded = ConfigStore.Load(dir.File("cmdr.json"));

        Assert.Empty(loaded.InputChoices!["x"].Args);
        Assert.Empty(loaded.ValidateProblems());
    }

    [Fact]
    public void Load_ModeSuggest_IsSuggest()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "x": { "program": "p", "mode": "suggest" } } }""");

        CmdrConfig loaded = ConfigStore.Load(dir.File("cmdr.json"));

        Assert.Equal(InputChoicesMode.Suggest, loaded.InputChoices!["x"].Mode);
    }

    [Fact]
    public void Load_ModeSearch_IsSearch()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "x": { "program": "p", "mode": "search" } } }""");

        CmdrConfig loaded = ConfigStore.Load(dir.File("cmdr.json"));

        Assert.Equal(InputChoicesMode.Search, loaded.InputChoices!["x"].Mode);
    }

    [Fact]
    public void Load_ModeOmitted_IsNull()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "x": { "program": "p" } } }""");

        CmdrConfig loaded = ConfigStore.Load(dir.File("cmdr.json"));

        Assert.Null(loaded.InputChoices!["x"].Mode);
    }

    [Fact]
    public void Load_UnknownMode_IsAConfigError_NamingTheFile()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "x": { "program": "p", "mode": "free" } } }""");

        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(path));

        Assert.Contains(path, ex.Message);
        Assert.Contains("inputChoices.x.mode", ex.Message);
    }

    [Fact]
    public void RoundTrips_ModeSuggest()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        var config = new CmdrConfig
        {
            Version = 4,
            InputChoices = Choices("x", new InputChoicesSpec { Program = "list", Mode = InputChoicesMode.Suggest }),
            Groups = { Group("g", null) },
        };

        ConfigStore.Save(config, path);
        CmdrConfig loaded = ConfigStore.Load(path);

        Assert.Equal(InputChoicesMode.Suggest, loaded.InputChoices!["x"].Mode);
        Assert.Equal("suggest", ChoiceEntry(File.ReadAllBytes(path)).GetProperty("mode").GetString());
    }

    [Fact]
    public void Serialize_OmitsMode_WhenNull()
    {
        JsonElement entry = ChoiceEntry(ConfigStore.Serialize(TopLevel(Program("list"))));

        Assert.False(entry.TryGetProperty("mode", out _));
    }

    // The top-level entry "x" of a serialized configuration. Its text is not searched for "mode", since groups always write a mode.
    private static JsonElement ChoiceEntry(byte[] bytes)
    {
        using JsonDocument document = JsonDocument.Parse(bytes);
        return document.RootElement.GetProperty("inputChoices").GetProperty("x").Clone();
    }

    [Fact]
    public void Clone_CopiesMode()
    {
        var spec = new InputChoicesSpec { Program = "list", Mode = InputChoicesMode.Suggest };

        InputChoicesSpec copy = spec.Clone();

        Assert.Equal(InputChoicesMode.Suggest, copy.Mode);
    }
}
