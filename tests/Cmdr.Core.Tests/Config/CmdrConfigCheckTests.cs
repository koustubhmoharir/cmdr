using Cmdr.Core.Config;
using Shared.Core;

namespace Cmdr.Core.Tests.Config;

public class CmdrConfigCheckTests
{
    private static CommandSpec Cmd(string name, string? logPath = null, bool logEnabled = false) =>
        new() { Name = name, Program = "dotnet", Log = new LogSpec { Enabled = logEnabled, Path = logPath } };

    private static GroupSpec Group(string name, params ItemSpec[] items) => new() { Name = name, Items = items.ToList() };

    private static void Save(TempDir dir, string relativePath, CmdrConfig config) => ConfigStore.Save(config, dir.File(relativePath));

    private static void Write(TempDir dir, string relativePath, string text)
    {
        string path = dir.File(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static IReadOnlyList<ConfigCheckProblem> Check(CmdrConfigCheck check, TempDir dir, string text) =>
        check.Check(dir.File("cmdr.json"), text, CancellationToken.None);

    [Fact]
    public void IdentityIsTheSchemaAndName()
    {
        var check = new CmdrConfigCheck();

        Assert.Equal(CmdrConfig.SchemaUri, check.SchemaId);
        Assert.Equal("cmdr", check.Name);
    }

    [Fact]
    public void ValidDocument_HasNoProblems()
    {
        using var dir = new TempDir();
        string text = System.Text.Encoding.UTF8.GetString(ConfigStore.Serialize(new CmdrConfig
        {
            Groups = { Group("g", Cmd("a"), Cmd("b")) },
        }));

        Assert.Empty(Check(new CmdrConfigCheck(), dir, text));
    }

    [Fact]
    public void DuplicateItemNames_PointAtTheLaterName()
    {
        using var dir = new TempDir();
        string text = """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "x" }, { "name": "c", "program": "y" } ] } ] }""";

        // Both commands also default to one log file, which is a second problem of the same document; only the duplicate is checked here.
        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, text), p => p.Message.Contains("duplicate", StringComparison.Ordinal));

        Assert.Equal(ConfigCheckSeverity.Error, problem.Severity);
        Assert.Equal("Group 'g': duplicate name 'c' (items #1, #2).", problem.Message);
        Assert.Equal("/groups/0/items/1/name", problem.Pointer);
        Assert.False(problem.OnKey);
    }

    [Fact]
    public void BaseFileError_IsReportedAtBaseWithItsRelativePath()
    {
        using var dir = new TempDir();
        Write(dir, "sub/base.json", """{ "groups": [ { "name": "x" }, { "name": "x" } ] }""");
        string text = """{ "base": "sub/base.json" }""";

        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, text));

        Assert.Equal(Path.Combine("sub", "base.json") + ": Duplicate group name 'x' (groups #1, #2).", problem.Message);
        Assert.Equal("/base", problem.Pointer);
    }

    [Fact]
    public void MissingBase_IsReportedAtBase_WithTheLoaderMessage()
    {
        using var dir = new TempDir();
        string text = """{ "base": "nope.json" }""";
        Write(dir, "cmdr.json", text);

        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, text));

        Assert.Equal("/base", problem.Pointer);
        ConfigException loader = Assert.Throws<ConfigException>(() => ConfigStore.LoadChain(dir.File("cmdr.json")));
        Assert.Equal(loader.Message, problem.Message);
    }

    [Fact]
    public void LogPathConflictWithBase_PointsAtTheOpenedCommandsLogPath()
    {
        using var dir = new TempDir();
        Write(dir, "base.json", """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "p", "log": { "enabled": true, "path": "same.log" } } ] } ] }""");
        string text = """{ "base": "base.json", "groups": [ { "name": "h", "items": [ { "name": "d", "program": "p", "log": { "enabled": true, "path": "same.log" } } ] } ] }""";

        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, text));

        Assert.Contains("Log path conflict", problem.Message, StringComparison.Ordinal);
        Assert.Equal("/groups/0/items/0/log/path", problem.Pointer);
    }

    [Fact]
    public void LogPathConflictEntirelyInBase_PointsAtBase()
    {
        using var dir = new TempDir();
        Write(dir, "base.json", """{ "groups": [ { "name": "g", "items": [ { "name": "a", "program": "p", "log": { "enabled": true, "path": "same.log" } }, { "name": "b", "program": "p", "log": { "enabled": true, "path": "same.log" } } ] } ] }""");

        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, """{ "base": "base.json" }"""));

        Assert.Equal("/base", problem.Pointer);
    }

    [Fact]
    public void BaseCache_ReadsOnlyWhenTheBaseFileChanges()
    {
        using var dir = new TempDir();
        Write(dir, "base.json", """{ "groups": [ { "name": "b1" } ] }""");
        string text = """{ "base": "base.json" }""";
        var check = new CmdrConfigCheck();

        Assert.Empty(Check(check, dir, text));
        Assert.Equal(1, check.BaseFileReads);

        Assert.Empty(Check(check, dir, text));
        Assert.Equal(1, check.BaseFileReads);

        // A different length: the new content is seen.
        Write(dir, "base.json", """{ "groups": [ { "name": "b1" }, { "name": "b1" } ] }""");
        ConfigCheckProblem changed = Assert.Single(Check(check, dir, text));
        Assert.Equal("base.json: Duplicate group name 'b1' (groups #1, #2).", changed.Message);
        Assert.Equal(2, check.BaseFileReads);

        // The same length, but a later write time: read again.
        string sameLength = """{ "groups": [ { "name": "b2" }, { "name": "b2" } ] }""";
        Write(dir, "base.json", sameLength);
        File.SetLastWriteTimeUtc(dir.File("base.json"), DateTime.UtcNow.AddHours(-1));
        Assert.Single(Check(check, dir, text));
        int afterWrite = check.BaseFileReads;
        Assert.Equal(3, afterWrite);

        File.SetLastWriteTimeUtc(dir.File("base.json"), DateTime.UtcNow.AddHours(-2));
        Assert.Single(Check(check, dir, text));
        Assert.Equal(4, check.BaseFileReads);
    }

    [Fact]
    public void BaseCache_CachesAParseFailureAndRereadsWhenFixed()
    {
        using var dir = new TempDir();
        Write(dir, "base.json", "{ bad");
        string text = """{ "base": "base.json" }""";
        var check = new CmdrConfigCheck();

        ConfigCheckProblem broken = Assert.Single(Check(check, dir, text));
        Assert.StartsWith("base.json: ", broken.Message, StringComparison.Ordinal);
        Assert.Equal("/base", broken.Pointer);
        Assert.Single(Check(check, dir, text));
        Assert.Equal(1, check.BaseFileReads);

        Write(dir, "base.json", """{ "groups": [] }""");
        Assert.Empty(Check(check, dir, text));
        Assert.Equal(2, check.BaseFileReads);
    }

    [Fact]
    public void MissingBase_IsNotCachedAsPresent()
    {
        using var dir = new TempDir();
        string text = """{ "base": "later.json" }""";
        var check = new CmdrConfigCheck();

        Assert.Single(Check(check, dir, text));
        Write(dir, "later.json", """{ "groups": [] }""");

        Assert.Empty(Check(check, dir, text));
    }

    [Fact]
    public void MalformedText_IsOneProblemWithoutPointer()
    {
        using var dir = new TempDir();

        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, "{ bad"));

        Assert.Null(problem.Pointer);
        Assert.NotEmpty(problem.Message);
    }

    [Fact]
    public void MalformedTextWithReadablePath_PointsAtTheValue()
    {
        using var dir = new TempDir();

        ConfigCheckProblem problem = Assert.Single(Check(new CmdrConfigCheck(), dir, """{ "bufferLines": "x" }"""));

        Assert.Equal("/bufferLines", problem.Pointer);
    }

    [Fact]
    public void InvalidPath_IsOneProblemWithoutPointer()
    {
        ConfigCheckProblem problem = Assert.Single(new CmdrConfigCheck().Check("bad\0path.json", "{}", CancellationToken.None));

        Assert.Null(problem.Pointer);
        Assert.StartsWith("Invalid configuration path", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Garbage_NeverThrows()
    {
        using var dir = new TempDir();
        var check = new CmdrConfigCheck();
        string[] garbage =
        [
            "",
            "null",
            "[]",
            "42",
            "\"s\"",
            "\u0000",
            "﻿",
            "{\"groups\":5}",
            "{\"groups\":[1]}",
            "{\"groups\":[{\"items\":[{\"program\":\"x\",\"args\":[1]}]}]}",
            "{\"base\":5}",
            "{\"base\":\"\"}",
            "{\"base\":\"sub/../../x.json\"}",
            "{\"groups\":[{\"name\":\"g\",\"items\":[{\"name\":\"c\",\"program\":\"x\",\"log\":{\"enabled\":\"yes\"}}]}]}",
        ];

        foreach (string text in garbage)
        {
            IReadOnlyList<ConfigCheckProblem> problems = check.Check(dir.File("cmdr.json"), text, CancellationToken.None);
            Assert.All(problems, p => Assert.Equal(ConfigCheckSeverity.Error, p.Severity));
        }
    }

    [Fact]
    public void Cancelled_ThrowsOperationCanceled()
    {
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => new CmdrConfigCheck().Check(dir.File("cmdr.json"), "{}", cts.Token));
    }

    // The chain validation of the existing scenarios: ValidateChainProblems must give the messages of ValidateChain, in the same order,
    // and the opened-only log errors must agree too.
    [Fact]
    public void ValidateChainProblems_AgreesWithValidateChain_OnBaseAndOpenedLogConflict()
    {
        using var dir = new TempDir();
        Save(dir, "base.json", new CmdrConfig { Groups = { Group("g", Cmd("a b")) } });
        Save(dir, "cmdr.json", new CmdrConfig { Base = "base.json", Groups = { Group("g", Cmd("a_b")) } });

        AssertAgrees(dir, expectedPointers: ["/groups/0/items/0"]);
    }

    [Fact]
    public void ValidateChainProblems_AgreesWithValidateChain_OnConflictEntirelyWithinBase()
    {
        using var dir = new TempDir();
        Save(dir, "base.json", new CmdrConfig { Groups = { Group("g", Cmd("a b"), Cmd("a_b")) } });
        Save(dir, "cmdr.json", new CmdrConfig { Base = "base.json", Groups = { Group("h", Cmd("c")) } });

        AssertAgrees(dir, expectedPointers: ["/base"]);
    }

    [Fact]
    public void ValidateChainProblems_AgreesWithValidateChain_OnDuplicateInBase()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "base": "sub/base.json" }""");
        Write(dir, "sub/base.json", """{ "groups": [ { "name": "x" }, { "name": "x" } ] }""");

        AssertAgrees(dir, expectedPointers: ["/base"]);
    }

    [Fact]
    public void ValidateChainProblems_AgreesWithValidateChain_OnDuplicateInMain()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "base": "base.json", "groups": [ { "name": "x" }, { "name": "x" } ] }""");
        Write(dir, "base.json", """{ "groups": [] }""");

        AssertAgrees(dir, expectedPointers: ["/groups/1/name"]);
    }

    [Fact]
    public void ValidateChainProblems_AgreesWithValidateChain_OnBlankBase()
    {
        using var dir = new TempDir();
        Write(dir, "cmdr.json", """{ "base": "  " }""");

        AssertAgrees(dir, expectedPointers: ["/base"]);
    }

    [Fact]
    public void ValidateChainProblems_AgreesWithValidateChain_OnFolderConflictInOpened()
    {
        using var dir = new TempDir();
        Write(
            dir,
            "cmdr.json",
            """{ "groups": [ { "name": "g", "items": [ { "name": "a", "program": "p", "log": { "enabled": true, "path": "x" } }, { "name": "b", "program": "p", "log": { "enabled": true, "path": "x/y.log" } } ] } ] }""");

        AssertAgrees(dir, expectedPointers: ["/groups/0/items/0/log/path"]);
    }

    private static void AssertAgrees(TempDir dir, string[] expectedPointers)
    {
        IReadOnlyList<ConfigFile> chain = ConfigStore.LoadChain(dir.File("cmdr.json"));

        IReadOnlyList<string> messages = ConfigStore.ValidateChain(chain);
        IReadOnlyList<ConfigCheckProblem> problems = ConfigStore.ValidateChainProblems(chain);

        Assert.Equal(messages, problems.Select(p => p.Message));
        Assert.Equal(expectedPointers, problems.Select(p => p.Pointer));
        Assert.Equal(
            ConfigStore.LogPathErrors(chain, onlyInvolvingOpened: true),
            ConfigStore.LogPathProblems(chain, onlyInvolvingOpened: true).Select(p => p.Message));
    }
}
