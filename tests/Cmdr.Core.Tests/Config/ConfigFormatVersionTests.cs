using System.Text;
using System.Text.Json.Nodes;
using Cmdr.Core.Config;
using Shared.Core;

namespace Cmdr.Core.Tests.Config;

public class ConfigFormatVersionTests
{
    private const string TooNewDetail = "uses configuration format 5, but cmdr ";

    private static GroupSpec Group(string name, params ItemSpec[] items) => new() { Name = name, Items = items.ToList() };

    private static void Write(TempDir dir, string relativePath, string text)
    {
        string path = dir.File(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Text(CmdrConfig config) => Encoding.UTF8.GetString(ConfigStore.Serialize(config));

    [Fact]
    public void FormatVersion_IsFour()
    {
        Assert.Equal(4, CmdrConfig.FormatVersion);
    }

    [Fact]
    public void Load_NewerFormat_RefusedWithUpgradeMessage_EvenWithUnknownMode()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        Write(dir, "cmdr.json", """{ "version": 5, "groups": [ { "name": "g", "mode": "future", "items": [] } ] }""");

        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(path));

        Assert.Equal("/version", ex.Pointer);
        Assert.StartsWith($"Configuration file '{path}' {TooNewDetail}", ex.Message);
        Assert.Contains("Upgrade cmdr to open it.", ex.Message);
        Assert.Equal(ex.Message, $"Configuration file '{path}' {ex.Detail}");
    }

    [Fact]
    public void Parse_NewerFormat_IsRefused()
    {
        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Parse("/x/cmdr.json", """{ "version": 5 }"""));

        Assert.Equal("/version", ex.Pointer);
        Assert.StartsWith("uses configuration format 5, but cmdr ", ex.Detail);
    }

    [Fact]
    public void LoadChain_BaseFileOfNewerFormat_IsRefused()
    {
        using var dir = new TempDir();
        Write(dir, "base.json", """{ "version": 5, "groups": [] }""");
        string path = dir.File("cmdr.json");
        Write(dir, "cmdr.json", """{ "base": "base.json", "groups": [] }""");

        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.LoadChain(path));

        Assert.Equal("/version", ex.Pointer);
        Assert.Contains(dir.File("base.json"), ex.Message);
        Assert.Contains(TooNewDetail, ex.Message);
    }

    [Fact]
    public void Version2_Loads()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 2, "groups": [ { "name": "g", "mode": "exclusive", "items": [] } ] }""");

        CmdrConfig config = ConfigStore.Load(dir.File("cmdr.json"));

        Assert.Equal(2, config.Version);
        Assert.Equal(GroupMode.Exclusive, config.Groups[0].Mode);
    }

    [Fact]
    public void Exclusive_RoundTrips()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        var config = new CmdrConfig { Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        ConfigStore.Save(config, path);
        CmdrConfig loaded = ConfigStore.Load(path);

        Assert.Equal(GroupMode.Exclusive, loaded.Groups[0].Mode);
        Assert.Equal(2, loaded.Version);
        Assert.Contains("\"mode\": \"exclusive\"", File.ReadAllText(path));
    }

    [Fact]
    public void Serialize_WritesVersion2_WhenTopLevelGroupIsExclusive_AfterSchema()
    {
        var config = new CmdrConfig { Schema = CmdrConfig.SchemaUri, Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(2, root["version"]!.GetValue<int>());
        Assert.Equal(new[] { "$schema", "version", "bufferLines", "groups" }, root.Select(p => p.Key).Take(4).ToArray());
    }

    [Fact]
    public void Serialize_WritesVersion2_WhenNestedGroupIsExclusive()
    {
        var inner = Group("inner");
        inner.Mode = GroupMode.Exclusive;
        var config = new CmdrConfig { Groups = { Group("outer", inner) } };

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(2, root["version"]!.GetValue<int>());
    }

    [Fact]
    public void Serialize_OmitsVersion_WhenNoneDeclaredAndNoGroupIsExclusive()
    {
        var config = new CmdrConfig { Groups = { Group("g") } };

        string text = Text(config);

        Assert.DoesNotContain("\"version\"", text);
        Assert.Null(config.Version);
    }

    [Fact]
    public void Serialize_KeepsDeclaredVersion1_WhenNoGroupIsExclusive()
    {
        var config = new CmdrConfig { Version = 1, Groups = { Group("g") } };

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(1, root["version"]!.GetValue<int>());
    }

    [Fact]
    public void Serialize_RaisesDeclaredVersion1_WhenAGroupIsExclusive()
    {
        var config = new CmdrConfig { Version = 1, Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(2, root["version"]!.GetValue<int>());
    }

    [Fact]
    public void Serialize_KeepsDeclaredVersion2_WhenFileNoLongerUsesExclusive()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 2, "groups": [ { "name": "g", "mode": "sequential", "items": [] } ] }""");
        CmdrConfig config = ConfigStore.Load(dir.File("cmdr.json"));

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(2, root["version"]!.GetValue<int>());
    }

    [Fact]
    public void Serialize_LeavesVersionBelowOneForValidation()
    {
        var config = new CmdrConfig { Version = 0, Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        ConfigStore.Serialize(config);

        Assert.Equal(0, config.Version);
    }

    [Fact]
    public void Load_MissingFile_GivesVersion1()
    {
        using var dir = new TempDir();

        Assert.Equal(1, ConfigStore.Load(dir.File("new.json")).Version);
    }

    [Fact]
    public void ValidateProblems_ExclusiveWithoutVersion_PointsAtTheMode()
    {
        var config = new CmdrConfig { Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("Group 'g' uses mode 'exclusive', which needs \"version\": 2 at the top of the file.", problem.Message);
        Assert.Equal("/groups/0/mode", problem.Pointer);
    }

    [Fact]
    public void ValidateProblems_NestedExclusiveWithoutVersion_NamesThePathAndPointsAtTheMode()
    {
        var inner = Group("inner");
        inner.Mode = GroupMode.Exclusive;
        var config = new CmdrConfig { Groups = { Group("outer", Group("middle", inner)) } };

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("Group 'outer › middle › inner' uses mode 'exclusive', which needs \"version\": 2 at the top of the file.", problem.Message);
        Assert.Equal("/groups/0/items/0/items/0/mode", problem.Pointer);
    }

    [Fact]
    public void ValidateProblems_ExclusiveWithVersion2_HasNoProblem()
    {
        var config = new CmdrConfig { Version = 2, Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void ValidateProblems_VersionBelowOne_IsAnError()
    {
        var config = new CmdrConfig { Version = 0 };

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("version must be 1 or more.", problem.Message);
        Assert.Equal("/version", problem.Pointer);
    }

    [Fact]
    public void RequiredFormatVersion_IsTwoOnlyWhenSomeGroupIsExclusive()
    {
        var config = new CmdrConfig { Groups = { Group("g") } };
        Assert.Equal(1, config.RequiredFormatVersion());

        config.Groups[0].Mode = GroupMode.Exclusive;
        Assert.Equal(2, config.RequiredFormatVersion());
    }

    [Fact]
    public void CmdrConfigCheck_NewerFormat_ReportsProblemAtVersion()
    {
        string path = Path.Combine(Path.GetTempPath(), "cmdr-format-check", "cmdr.json");

        IReadOnlyList<ConfigCheckProblem> problems = new CmdrConfigCheck().Check(path, """{ "version": 5 }""", CancellationToken.None);

        ConfigCheckProblem problem = Assert.Single(problems);
        Assert.Equal("/version", problem.Pointer);
        Assert.Contains(TooNewDetail, problem.Message);
    }

    private static CommandSpec Cmd(string name, params string[] secret) => new() { Name = name, Program = "tool", Secret = secret.ToList() };

    private static CommandSpec CmdWithStdinJson(string name) =>
        new() { Name = name, Program = "tool", StdinJson = new Dictionary<string, string> { ["k"] = "v" } };

    [Fact]
    public void RequiredFormatVersion_IsThreeForStdinJson()
    {
        var config = new CmdrConfig { Groups = { Group("g", CmdWithStdinJson("c")) } };

        Assert.Equal(3, config.RequiredFormatVersion());
    }

    [Fact]
    public void RequiredFormatVersion_IsThreeForAnInputSecretAtEachLevel()
    {
        Assert.Equal(3, new CmdrConfig { Secret = new() { "input:x" }, Groups = { Group("g") } }.RequiredFormatVersion());
        Assert.Equal(3, new CmdrConfig { Groups = { new GroupSpec { Name = "g", Secret = new() { "input:x" } } } }.RequiredFormatVersion());
        Assert.Equal(3, new CmdrConfig { Groups = { Group("outer", Group("inner", Cmd("c", "input:x"))) } }.RequiredFormatVersion());
    }

    [Fact]
    public void RequiredFormatVersion_EnvSecretsAloneStayAtOne()
    {
        var config = new CmdrConfig { Secret = new() { "TOKEN", "input" }, Groups = { Group("g", Cmd("c", "TOKEN")) } };

        Assert.Equal(1, config.RequiredFormatVersion());
    }

    [Fact]
    public void Serialize_RaisesDeclaredVersion2To3_WhenACommandHasStdinJson()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 2, "groups": [ { "name": "g", "items": [] } ] }""");
        CmdrConfig config = ConfigStore.Load(dir.File("cmdr.json"));
        config.Groups[0].Items.Add(CmdWithStdinJson("c"));

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(3, root["version"]!.GetValue<int>());
    }

    [Fact]
    public void Serialize_WritesVersion3_AfterSchema_WhenAnInputIsSecret()
    {
        var config = new CmdrConfig { Schema = CmdrConfig.SchemaUri, Secret = new() { "input:x" }, Groups = { Group("g") } };

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(3, root["version"]!.GetValue<int>());
        Assert.Equal(new[] { "$schema", "version", "secret", "bufferLines", "groups" }, root.Select(p => p.Key).Take(5).ToArray());
    }

    [Fact]
    public void NormalizeVersion_RaisesVersion2To3_ForStdinJson_AndKeepsVersion3()
    {
        var config = new CmdrConfig { Version = 2, Groups = { Group("g", CmdWithStdinJson("c")) } };

        config.NormalizeVersion();
        Assert.Equal(3, config.Version);

        config.Version = 3;
        config.NormalizeVersion();
        Assert.Equal(3, config.Version);
    }

    [Fact]
    public void ValidateProblems_StdinJsonWithoutVersion3_PointsAtTheMember()
    {
        var config = new CmdrConfig { Version = 2, Groups = { Group("g", CmdWithStdinJson("c")) } };

        ConfigCheckProblem problem = Assert.Single(config.ValidateProblems());

        Assert.Equal("Command 'g › c' uses 'stdinJson', which needs \"version\": 3 at the top of the file.", problem.Message);
        Assert.Equal("/groups/0/items/0/stdinJson", problem.Pointer);
    }

    [Fact]
    public void ValidateProblems_StdinJsonWithVersion3_HasNoProblem()
    {
        var config = new CmdrConfig { Version = 3, Groups = { Group("g", CmdWithStdinJson("c")) } };

        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void ValidateProblems_InputSecretWithoutVersion3_PointsAtTheEntryAtEachLevel()
    {
        var config = new CmdrConfig
        {
            Version = 2,
            Secret = new() { "input:top" },
            Groups = { new GroupSpec { Name = "g", Secret = new() { "input:grp" }, Items = { Cmd("c", "X", "input:cmd") } } },
        };

        List<ConfigCheckProblem> problems = config.ValidateProblems().ToList();

        Assert.Equal(3, problems.Count);
        Assert.Equal("Top level declares the secret input 'top', which needs \"version\": 3 at the top of the file.", problems[0].Message);
        Assert.Equal("/secret/0", problems[0].Pointer);
        Assert.Equal("Group 'g' declares the secret input 'grp', which needs \"version\": 3 at the top of the file.", problems[1].Message);
        Assert.Equal("/groups/0/secret/0", problems[1].Pointer);
        Assert.Equal("Command 'g › c' declares the secret input 'cmd', which needs \"version\": 3 at the top of the file.", problems[2].Message);
        Assert.Equal("/groups/0/items/0/secret/1", problems[2].Pointer);
    }

    [Fact]
    public void ValidateProblems_Version2WithExclusiveGroup_HasNoProblem()
    {
        var config = new CmdrConfig { Version = 2, Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void ValidateProblems_Version1WithExclusiveAndInputSecret_ReportsBoth()
    {
        var config = new CmdrConfig { Version = 1, Secret = new() { "input:x" }, Groups = { Group("g") } };
        config.Groups[0].Mode = GroupMode.Exclusive;

        List<string> messages = config.Validate().ToList();

        Assert.Equal(2, messages.Count);
        Assert.Contains("Group 'g' uses mode 'exclusive', which needs \"version\": 2 at the top of the file.", messages);
        Assert.Contains("Top level declares the secret input 'x', which needs \"version\": 3 at the top of the file.", messages);
    }

    private static Dictionary<string, InputChoicesSpec> Choices() => new() { ["x"] = new InputChoicesSpec { Program = "list" } };

    [Fact]
    public void RequiredFormatVersion_IsFourForInputChoicesAtEachLevel()
    {
        Assert.Equal(4, new CmdrConfig { InputChoices = Choices(), Groups = { Group("g") } }.RequiredFormatVersion());
        Assert.Equal(4, new CmdrConfig { Groups = { new GroupSpec { Name = "g", InputChoices = Choices() } } }.RequiredFormatVersion());
        Assert.Equal(4, new CmdrConfig { Groups = { Group("outer", Group("inner", new CommandSpec { Name = "c", Program = "tool", InputChoices = Choices() })) } }
            .RequiredFormatVersion());
    }

    [Fact]
    public void RequiredFormatVersion_InputChoicesWinOverEveryOlderFeature()
    {
        var config = new CmdrConfig { Secret = new() { "input:x" }, Groups = { Group("g", CmdWithStdinJson("c")) } };
        config.Groups[0].Mode = GroupMode.Exclusive;
        config.Groups[0].InputChoices = Choices();

        Assert.Equal(4, config.RequiredFormatVersion());
    }

    [Fact]
    public void Serialize_RaisesDeclaredVersion3To4_WhenACommandHasInputChoices()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 3, "groups": [ { "name": "g", "items": [] } ] }""");
        CmdrConfig config = ConfigStore.Load(dir.File("cmdr.json"));
        config.Groups[0].Items.Add(new CommandSpec { Name = "c", Program = "tool", InputChoices = Choices() });

        JsonObject root = JsonNode.Parse(ConfigStore.Serialize(config))!.AsObject();

        Assert.Equal(4, root["version"]!.GetValue<int>());
    }

    [Fact]
    public void Version4_WithInputChoices_Loads()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "version": 4, "inputChoices": { "a": { "program": "p" } }, "groups": [] }""");

        CmdrConfig config = ConfigStore.Load(dir.File("cmdr.json"));

        Assert.Equal(4, config.Version);
        Assert.Equal("p", config.InputChoices!["a"].Program);
        Assert.Empty(config.ValidateProblems());
    }

    [Fact]
    public void ValidateProblems_InputChoicesBelowVersion4_PointsAtEachMember()
    {
        var command = new CommandSpec { Name = "c", Program = "tool", InputChoices = Choices() };
        var group = new GroupSpec { Name = "g", InputChoices = Choices(), Items = { command } };
        var config = new CmdrConfig { Version = 3, InputChoices = Choices(), Groups = { group } };

        List<ConfigCheckProblem> problems = config.ValidateProblems().ToList();

        Assert.Equal(3, problems.Count);
        Assert.Equal("Top level uses 'inputChoices', which needs \"version\": 4 at the top of the file.", problems[0].Message);
        Assert.Equal("/inputChoices", problems[0].Pointer);
        Assert.Equal("Group 'g' uses 'inputChoices', which needs \"version\": 4 at the top of the file.", problems[1].Message);
        Assert.Equal("/groups/0/inputChoices", problems[1].Pointer);
        Assert.Equal("Command 'g › c' uses 'inputChoices', which needs \"version\": 4 at the top of the file.", problems[2].Message);
        Assert.Equal("/groups/0/items/0/inputChoices", problems[2].Pointer);
    }

    [Fact]
    public void ValidateProblems_InputChoicesAtVersion4_HasNoVersionProblem()
    {
        var config = new CmdrConfig { Version = 4, Groups = { new GroupSpec { Name = "g", InputChoices = Choices() } } };

        Assert.Empty(config.ValidateProblems());
    }
}
