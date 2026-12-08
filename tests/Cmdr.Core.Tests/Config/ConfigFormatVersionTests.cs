using System.Text;
using System.Text.Json.Nodes;
using Cmdr.Core.Config;
using Shared.Core;

namespace Cmdr.Core.Tests.Config;

public class ConfigFormatVersionTests
{
    private const string TooNewDetail = "uses configuration format 3, but cmdr ";

    private static GroupSpec Group(string name, params ItemSpec[] items) => new() { Name = name, Items = items.ToList() };

    private static void Write(TempDir dir, string relativePath, string text)
    {
        string path = dir.File(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Text(CmdrConfig config) => Encoding.UTF8.GetString(ConfigStore.Serialize(config));

    [Fact]
    public void FormatVersion_IsTwo()
    {
        Assert.Equal(2, CmdrConfig.FormatVersion);
    }

    [Fact]
    public void Load_NewerFormat_RefusedWithUpgradeMessage_EvenWithUnknownMode()
    {
        using var dir = new TempDir();
        string path = dir.File("cmdr.json");
        Write(dir, "cmdr.json", """{ "version": 3, "groups": [ { "name": "g", "mode": "future", "items": [] } ] }""");

        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(path));

        Assert.Equal("/version", ex.Pointer);
        Assert.StartsWith($"Configuration file '{path}' {TooNewDetail}", ex.Message);
        Assert.Contains("Upgrade cmdr to open it.", ex.Message);
        Assert.Equal(ex.Message, $"Configuration file '{path}' {ex.Detail}");
    }

    [Fact]
    public void Parse_NewerFormat_IsRefused()
    {
        ConfigException ex = Assert.Throws<ConfigException>(() => ConfigStore.Parse("/x/cmdr.json", """{ "version": 3 }"""));

        Assert.Equal("/version", ex.Pointer);
        Assert.StartsWith("uses configuration format 3, but cmdr ", ex.Detail);
    }

    [Fact]
    public void LoadChain_BaseFileOfNewerFormat_IsRefused()
    {
        using var dir = new TempDir();
        Write(dir, "base.json", """{ "version": 3, "groups": [] }""");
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

        IReadOnlyList<ConfigCheckProblem> problems = new CmdrConfigCheck().Check(path, """{ "version": 3 }""", CancellationToken.None);

        ConfigCheckProblem problem = Assert.Single(problems);
        Assert.Equal("/version", problem.Pointer);
        Assert.Contains(TooNewDetail, problem.Message);
    }
}
