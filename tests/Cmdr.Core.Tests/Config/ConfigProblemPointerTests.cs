using System.Text.Json.Nodes;
using Cmdr.Core.Config;
using Shared.Core;
using Shared.Processes;

namespace Cmdr.Core.Tests.Config;

// Every rule of CmdrConfig.Validate, with the pointer its problem carries. Each case also checks that the pointer resolves in the
// configuration as saved (ConfigStore.Serialize), and that Validate reports the same messages in the same order.
public class ConfigProblemPointerTests
{
    private static GroupSpec Group(string name, params ItemSpec[] items) => new() { Name = name, Items = items.ToList() };

    private static CommandSpec Cmd(string name = "c", string program = "dotnet") => new() { Name = name, Program = program };

    private static CmdrConfig WithItem(ItemSpec item) => new() { Groups = { Group("g", item) } };

    // The one problem with this message: its severity, pointer and OnKey, and that its pointer resolves in the saved JSON.
    private static void AssertProblem(CmdrConfig config, string message, string pointer, bool onKey = false)
    {
        IReadOnlyList<ConfigCheckProblem> problems = config.ValidateProblems();
        ConfigCheckProblem problem = Assert.Single(problems, p => p.Message == message);
        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
        Assert.Equal(pointer, problem.Pointer);
        Assert.Equal(onKey, problem.OnKey);
        Assert.Equal(problems.Select(p => p.Message), config.Validate());
        Assert.True(Resolves(config, pointer, onKey), $"Pointer '{pointer}' (onKey {onKey}) does not resolve in the saved JSON.");
    }

    // Walks the pointer in the JSON written by ConfigStore.Serialize. With onKey the last segment must be a member name of its parent object.
    private static bool Resolves(CmdrConfig config, string pointer, bool onKey)
    {
        JsonNode? node = JsonNode.Parse(ConfigStore.Serialize(config));
        string[] segments = pointer.Length == 0 ? [] : pointer[1..].Split('/').Select(Unescape).ToArray();
        int count = onKey ? segments.Length - 1 : segments.Length;
        for (int i = 0; i < count; i++)
        {
            switch (node)
            {
                case JsonObject obj when obj.ContainsKey(segments[i]):
                    node = obj[segments[i]];
                    break;
                case JsonArray arr when int.TryParse(segments[i], out int index) && index < arr.Count:
                    node = arr[index];
                    break;
                default:
                    return false;
            }
        }

        if (!onKey)
        {
            return true;
        }

        return node is JsonObject parent && parent.ContainsKey(segments[^1]);

        static string Unescape(string segment) => segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
    }

    private static string Placeholder(string text) => Placeholders.Errors(text)[0];

    [Fact]
    public void Base_Blank_PointsAtBase()
    {
        AssertProblem(new CmdrConfig { Base = " " }, "base must not be blank.", "/base");
    }

    [Fact]
    public void BufferLines_NotPositive_PointsAtBufferLines()
    {
        AssertProblem(new CmdrConfig { BufferLines = 0 }, "bufferLines must be greater than 0 (got 0).", "/bufferLines");
    }

    [Fact]
    public void TopLevelEnv_NulInName_PointsAtKey()
    {
        var config = new CmdrConfig { Env = new Dictionary<string, string?> { ["A\0B"] = "x" } };

        AssertProblem(config, "Top level: env name 'A?B' contains a NUL character.", "/env/A\0B", onKey: true);
    }

    [Fact]
    public void TopLevelEnv_NulInValue_PointsAtEntry()
    {
        var config = new CmdrConfig { Env = new Dictionary<string, string?> { ["A"] = "x\0" } };

        AssertProblem(config, "Top level: env 'A' value contains a NUL character.", "/env/A");
    }

    [Fact]
    public void TopLevelEnv_MalformedPlaceholder_PointsAtEntry()
    {
        var config = new CmdrConfig { Env = new Dictionary<string, string?> { ["A"] = "${abc" } };

        AssertProblem(config, $"Top level: env 'A': {Placeholder("${abc")}", "/env/A");
    }

    [Fact]
    public void EnvScript_BlankProgram_PointsAtProgram()
    {
        var config = new CmdrConfig { EnvScript = new EnvScriptSpec { Program = " " } };

        AssertProblem(config, "envScript: program must not be blank.", "/envScript/program");
    }

    [Fact]
    public void EnvScript_NullArgument_PointsAtArgument()
    {
        var config = new CmdrConfig { EnvScript = new EnvScriptSpec { Program = "x", Args = [null!] } };

        AssertProblem(config, "envScript: argument 1 must be a string, not null.", "/envScript/args/0");
    }

    [Fact]
    public void EnvScript_NulInArgument_PointsAtArgument()
    {
        var config = new CmdrConfig { EnvScript = new EnvScriptSpec { Program = "x", Args = ["a\0"] } };

        AssertProblem(config, "envScript: argument 1 contains a NUL character.", "/envScript/args/0");
    }

    [Fact]
    public void EnvScript_MalformedPlaceholderInArgument_PointsAtArgument()
    {
        var config = new CmdrConfig { EnvScript = new EnvScriptSpec { Program = "x", Args = ["${abc"] } };

        AssertProblem(config, $"envScript: argument 1: {Placeholder("${abc")}", "/envScript/args/0");
    }

    [Fact]
    public void EnvScript_CwdWithCwdPlaceholder_PointsAtCwd()
    {
        var config = new CmdrConfig { EnvScript = new EnvScriptSpec { Program = "x", Cwd = "${cwd}" } };

        AssertProblem(config, "envScript: cwd: ${cwd} is not allowed in cwd", "/envScript/cwd");
    }

    [Fact]
    public void EnvScript_NonPositiveTimeout_PointsAtTimeoutSeconds()
    {
        var config = new CmdrConfig { EnvScript = new EnvScriptSpec { Program = "x", TimeoutSeconds = 0 } };

        AssertProblem(config, "envScript: timeoutSeconds must be greater than 0 (got 0).", "/envScript/timeoutSeconds");
    }

    [Fact]
    public void BaseEnv_WithoutBase_PointsAtBaseEnv()
    {
        var config = new CmdrConfig { BaseEnv = ["A"] };

        AssertProblem(config, "baseEnv needs base.", "/baseEnv");
    }

    [Fact]
    public void BaseEnv_InvalidName_PointsAtElement()
    {
        var config = new CmdrConfig { Base = "base.json", BaseEnv = ["A", ""] };

        AssertProblem(config, "baseEnv: name '' is not a valid environment variable name.", "/baseEnv/1");
    }

    [Fact]
    public void BaseEnv_DuplicateName_PointsAtSecondOccurrence()
    {
        var config = new CmdrConfig { Base = "base.json", BaseEnv = ["A", "B", "A"] };

        AssertProblem(config, "baseEnv: duplicate name 'A' (#1, #3).", "/baseEnv/2");
    }

    [Fact]
    public void Secret_InvalidName_PointsAtElement()
    {
        var config = new CmdrConfig { Secret = ["x=y"] };

        AssertProblem(config, "secret: name 'x=y' is not a valid environment variable name.", "/secret/0");
    }

    [Fact]
    public void Secret_DuplicateName_PointsAtSecondOccurrence()
    {
        var config = new CmdrConfig { Secret = ["A", "B", "A"] };

        AssertProblem(config, "secret: duplicate name 'A' (#1, #3).", "/secret/2");
    }

    [Fact]
    public void Group_BlankName_PointsAtName()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = " " } } };

        AssertProblem(config, "Group #1: name must not be blank.", "/groups/0/name");
    }

    [Fact]
    public void Group_NulInCwd_PointsAtCwd()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", Cwd = "a\0" } } };

        AssertProblem(config, "Group 'g': cwd contains a NUL character.", "/groups/0/cwd");
    }

    [Fact]
    public void Group_CwdWithCwdPlaceholder_PointsAtCwd()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", Cwd = "${cwd}" } } };

        AssertProblem(config, "Group 'g': cwd: ${cwd} is not allowed in cwd", "/groups/0/cwd");
    }

    [Fact]
    public void Group_NulInEnvValue_PointsAtEntry()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", Env = new() { ["E"] = "x\0" } } } };

        AssertProblem(config, "Group 'g': env 'E' value contains a NUL character.", "/groups/0/env/E");
    }

    [Fact]
    public void Group_NulInEnvName_PointsAtKey()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", Env = new() { ["E\0"] = "x" } } } };

        AssertProblem(config, "Group 'g': env name 'E?' contains a NUL character.", "/groups/0/env/E\0", onKey: true);
    }

    [Fact]
    public void Group_MalformedPlaceholderInEnvValue_PointsAtEntry()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", Env = new() { ["E"] = "${abc" } } } };

        AssertProblem(config, $"Group 'g': env 'E': {Placeholder("${abc")}", "/groups/0/env/E");
    }

    [Fact]
    public void Group_EnvScriptBlankProgram_PointsAtEnvScriptProgram()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", EnvScript = new EnvScriptSpec { Program = "" } } } };

        AssertProblem(config, "Group 'g': envScript: program must not be blank.", "/groups/0/envScript/program");
    }

    [Fact]
    public void Group_InvalidSecretName_PointsAtElement()
    {
        var config = new CmdrConfig { Groups = { new GroupSpec { Name = "g", Secret = ["x="] } } };

        AssertProblem(config, "Group 'g': secret: name 'x=' is not a valid environment variable name.", "/groups/0/secret/0");
    }

    [Fact]
    public void Groups_DuplicateName_PointsAtLaterGroupName()
    {
        var config = new CmdrConfig { Groups = { Group("x"), Group("X") } };

        AssertProblem(config, "Duplicate group name 'x' (groups #1, #2).", "/groups/1/name");
    }

    [Fact]
    public void Item_BlankName_PointsAtItemName()
    {
        AssertProblem(WithItem(Cmd(name: " ")), "Group 'g' › command #1: name must not be blank.", "/groups/0/items/0/name");
    }

    [Fact]
    public void Command_BlankProgram_PointsAtProgram()
    {
        AssertProblem(WithItem(Cmd(program: " ")), "Group 'g' › command 'c': program must not be blank.", "/groups/0/items/0/program");
    }

    [Fact]
    public void Command_EmptyStopInput_PointsAtStopInput()
    {
        var cmd = Cmd();
        cmd.Stop = new StopSpec { Method = StopMethod.Input, Input = "" };

        AssertProblem(
            WithItem(cmd),
            "Group 'g' › command 'c': stop.input must not be empty when stop.method is 'input'.",
            "/groups/0/items/0/stop/input");
    }

    [Fact]
    public void Command_NullStopInput_PointsAtStop()
    {
        // A null input is not written, so the nearest member that exists is stop.
        var cmd = Cmd();
        cmd.Stop = new StopSpec { Method = StopMethod.Input, Input = null };

        AssertProblem(
            WithItem(cmd),
            "Group 'g' › command 'c': stop.input must not be empty when stop.method is 'input'.",
            "/groups/0/items/0/stop");
    }

    [Fact]
    public void Command_InputStopWithConsoleStdin_PointsAtCommand()
    {
        var cmd = Cmd();
        cmd.Stdin = StdinMode.Console;
        cmd.Stop = new StopSpec { Method = StopMethod.Input, Input = "x" };

        AssertProblem(
            WithItem(cmd),
            "Group 'g' › command 'c': stop.method 'input' needs stdin 'pipe' (there is nothing to write the stop input to).",
            "/groups/0/items/0");
    }

    [Fact]
    public void Command_MalformedPlaceholderInArgument_PointsAtArgument()
    {
        var cmd = Cmd();
        cmd.Args = ["${abc"];

        AssertProblem(WithItem(cmd), $"Group 'g' › command 'c': argument 1: {Placeholder("${abc")}", "/groups/0/items/0/args/0");
    }

    [Fact]
    public void Command_NulInArgument_PointsAtArgument()
    {
        var cmd = Cmd();
        cmd.Args = ["a\0", "b"];

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': argument 1 contains a NUL character.", "/groups/0/items/0/args/0");
    }

    [Fact]
    public void Command_NulInProgram_PointsAtProgram()
    {
        AssertProblem(WithItem(Cmd(program: "a\0")), "Group 'g' › command 'c': program contains a NUL character.", "/groups/0/items/0/program");
    }

    [Fact]
    public void Command_CwdWithCwdPlaceholder_PointsAtCwd()
    {
        var cmd = Cmd();
        cmd.Cwd = "${cwd}";

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': cwd: ${cwd} is not allowed in cwd", "/groups/0/items/0/cwd");
    }

    [Fact]
    public void Command_NulInEnvValue_PointsAtEntry()
    {
        var cmd = Cmd();
        cmd.Env = new() { ["E"] = "x\0" };

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': env 'E' value contains a NUL character.", "/groups/0/items/0/env/E");
    }

    [Fact]
    public void Command_MalformedPlaceholderInEnvValue_PointsAtEntry()
    {
        var cmd = Cmd();
        cmd.Env = new() { ["E"] = "${abc" };

        AssertProblem(WithItem(cmd), $"Group 'g' › command 'c': env 'E': {Placeholder("${abc")}", "/groups/0/items/0/env/E");
    }

    [Fact]
    public void Command_InvalidSecretName_PointsAtElement()
    {
        var cmd = Cmd();
        cmd.Secret = ["x="];

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': secret: name 'x=' is not a valid environment variable name.", "/groups/0/items/0/secret/0");
    }

    [Fact]
    public void Command_NulInStopInput_PointsAtStopInput()
    {
        var cmd = Cmd();
        cmd.Stop = new StopSpec { Method = StopMethod.Input, Input = "a\0" };

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': stop.input contains a NUL character.", "/groups/0/items/0/stop/input");
    }

    [Fact]
    public void Command_NulInLogPath_PointsAtLogPath()
    {
        var cmd = Cmd();
        cmd.Log = new LogSpec { Enabled = true, Path = "a\0" };

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': log.path contains a NUL character.", "/groups/0/items/0/log/path");
    }

    [Fact]
    public void Command_BlankReadyPattern_PointsAtReadyPattern()
    {
        var cmd = Cmd();
        cmd.Ready = new ReadySpec { Pattern = "" };

        AssertProblem(WithItem(cmd), "Group 'g' › command 'c': ready.pattern must not be blank.", "/groups/0/items/0/ready/pattern");
    }

    [Fact]
    public void Command_InvalidReadyPattern_PointsAtReadyPattern()
    {
        var cmd = Cmd();
        cmd.Ready = new ReadySpec { Pattern = "(" };

        AssertProblem(
            WithItem(cmd),
            "Group 'g' › command 'c': ready.pattern is not a valid regular expression: '('.",
            "/groups/0/items/0/ready/pattern");
    }

    [Fact]
    public void Command_BlankReadyBusy_PointsAtReadyBusy()
    {
        var cmd = Cmd();
        cmd.Ready = new ReadySpec { Pattern = "x", Busy = "" };

        AssertProblem(
            WithItem(cmd),
            "Group 'g' › command 'c': ready.busy must not be blank (omit it instead).",
            "/groups/0/items/0/ready/busy");
    }

    [Fact]
    public void Command_InvalidReadyBusy_PointsAtReadyBusy()
    {
        var cmd = Cmd();
        cmd.Ready = new ReadySpec { Pattern = "x", Busy = "(" };

        AssertProblem(
            WithItem(cmd),
            "Group 'g' › command 'c': ready.busy is not a valid regular expression: '('.",
            "/groups/0/items/0/ready/busy");
    }

    [Fact]
    public void NestedGroup_BlankName_PointsAtItemName()
    {
        var config = new CmdrConfig { Groups = { Group("g", new GroupSpec { Name = " " }) } };

        AssertProblem(config, "Group 'g' › #1: name must not be blank.", "/groups/0/items/0/name");
    }

    [Fact]
    public void NestedGroup_CwdWithCwdPlaceholder_PointsAtNestedCwd()
    {
        var config = new CmdrConfig { Groups = { Group("g", new GroupSpec { Name = "n", Cwd = "${cwd}" }) } };

        AssertProblem(config, "Group 'g' › 'n': cwd: ${cwd} is not allowed in cwd", "/groups/0/items/0/cwd");
    }

    [Fact]
    public void Items_DuplicateName_PointsAtLaterItemName()
    {
        var config = new CmdrConfig { Groups = { Group("g", Cmd("a"), Cmd("A")) } };

        AssertProblem(config, "Group 'g': duplicate name 'a' (items #1, #2).", "/groups/0/items/1/name");
    }

    [Fact]
    public void Groups_TooDeep_PointsAtTheGroupItemThatIsTooDeep()
    {
        // Level 1 is the top group; level 17 is the first too deep, the nested item of the level-16 group.
        GroupSpec node = new() { Name = "n17" };
        string label = "Group 'n1'";
        for (int level = 16; level >= 1; level--)
        {
            node = new GroupSpec { Name = $"n{level}", Items = { node } };
        }

        for (int level = 2; level <= 17; level++)
        {
            label += $" › 'n{level}'";
        }

        string pointer = "/groups/0" + string.Concat(Enumerable.Repeat("/items/0", 16));
        AssertProblem(
            new CmdrConfig { Groups = { node } },
            $"{label}: groups can be nested at most {CmdrConfig.MaxGroupDepth} levels deep.",
            pointer);
    }

    [Fact]
    public void ValidConfig_HasNoProblems()
    {
        var config = new CmdrConfig { Base = "base.json", BaseEnv = ["A"], Secret = ["S"], Groups = { Group("g", Cmd()) } };

        Assert.Empty(config.ValidateProblems());
        Assert.Empty(config.Validate());
    }
}
