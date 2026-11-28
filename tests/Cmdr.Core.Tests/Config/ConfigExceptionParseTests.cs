using Cmdr.Core.Config;

namespace Cmdr.Core.Tests.Config;

// ConfigException's Detail and Pointer for the loader's errors, with the message unchanged; and ConfigStore.Parse(path, text), which
// must agree with loading the same bytes from disk.
public class ConfigExceptionParseTests
{
    private sealed record Loaded(string FullPath, ConfigException FromFile, ConfigException FromText);

    // Throws the same error from the file (Load) and from the text (Parse). The file is written with the text's UTF-8 bytes.
    private static Loaded Both(string json)
    {
        using var dir = new TempDir();
        string file = dir.File("cmdr.json");
        File.WriteAllText(file, json);
        string full = Path.GetFullPath(file);
        ConfigException fromFile = Assert.Throws<ConfigException>(() => ConfigStore.Load(file));
        ConfigException fromText = Assert.Throws<ConfigException>(() => ConfigStore.Parse(full, json));
        Assert.Equal(fromFile.Message, fromText.Message);
        Assert.Equal(fromFile.Detail, fromText.Detail);
        Assert.Equal(fromFile.Pointer, fromText.Pointer);
        return new Loaded(full, fromFile, fromText);
    }

    private static string Nested(int groupLevels)
    {
        string inner = """{ "name": "deepest", "items": [] }""";
        for (int level = groupLevels - 1; level >= 1; level--)
        {
            inner = $$"""{ "name": "n{{level}}", "items": [ {{inner}} ] }""";
        }

        return $$"""{ "groups": [ {{inner}} ] }""";
    }

    [Fact]
    public void Legacy_CommandsList_HasDetailAndPointerOnCommands()
    {
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "commands": [] } ] }""");

        string detail = "groups[0] uses 'commands'; use 'items' instead of 'commands'.";
        Assert.Equal($"Configuration file '{loaded.FullPath}': {detail}", loaded.FromFile.Message);
        Assert.Equal(detail, loaded.FromFile.Detail);
        Assert.Equal("/groups/0/commands", loaded.FromFile.Pointer);
    }

    [Fact]
    public void Legacy_ProgramInGroups_HasDetailAndPointerOnProgram()
    {
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "program": "x" } ] }""");

        string detail = "groups[0] has 'program' (a command) but appears in 'groups'.";
        Assert.Equal($"Configuration file '{loaded.FullPath}': {detail}", loaded.FromFile.Message);
        Assert.Equal(detail, loaded.FromFile.Detail);
        Assert.Equal("/groups/0/program", loaded.FromFile.Pointer);
    }

    [Fact]
    public void NullTopLevelGroup_HasPointerOnTheGroup()
    {
        Loaded loaded = Both("""{ "groups": [ null ] }""");

        Assert.Equal($"Configuration file '{loaded.FullPath}': groups[0] must be an object, not null.", loaded.FromFile.Message);
        Assert.Equal("groups[0] must be an object, not null.", loaded.FromFile.Detail);
        Assert.Equal("/groups/0", loaded.FromFile.Pointer);
    }

    [Fact]
    public void NullItem_HasPointerOnTheItem()
    {
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "items": [ null ] } ] }""");

        Assert.Equal($"Configuration file '{loaded.FullPath}': groups[0].items[0] must be an object, not null.", loaded.FromFile.Message);
        Assert.Equal("/groups/0/items/0", loaded.FromFile.Pointer);
    }

    [Fact]
    public void GroupTooDeep_HasPointerOnTheNestedGroupItem()
    {
        Loaded loaded = Both(Nested(CmdrConfig.MaxGroupDepth + 1));

        string path = "groups[0]" + string.Concat(Enumerable.Repeat(".items[0]", CmdrConfig.MaxGroupDepth));
        string detail = $"{path} is nested deeper than {CmdrConfig.MaxGroupDepth} group levels.";
        Assert.Equal($"Configuration file '{loaded.FullPath}': {detail}", loaded.FromFile.Message);
        Assert.Equal(detail, loaded.FromFile.Detail);
        Assert.Equal("/groups/0" + string.Concat(Enumerable.Repeat("/items/0", CmdrConfig.MaxGroupDepth)), loaded.FromFile.Pointer);
    }

    [Fact]
    public void GroupAtMaxDepth_IsAccepted()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("cmdr.json"), Nested(CmdrConfig.MaxGroupDepth));

        Assert.NotNull(ConfigStore.Load(dir.File("cmdr.json")));
        Assert.NotNull(ConfigStore.Parse(dir.File("cmdr.json"), Nested(CmdrConfig.MaxGroupDepth)));
    }

    [Fact]
    public void NullArgument_HasPointerOnTheArgument()
    {
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "x", "args": [ "a", null ] } ] } ] }""");

        Assert.Equal(
            $"Configuration file '{loaded.FullPath}': groups[0].items[0].args[1] must be a string, not null.",
            loaded.FromFile.Message);
        Assert.Equal("groups[0].items[0].args[1] must be a string, not null.", loaded.FromFile.Detail);
        Assert.Equal("/groups/0/items/0/args/1", loaded.FromFile.Pointer);
    }

    [Fact]
    public void MalformedJson_WrongTypeWithReadablePath_HasPointerFromTheParserPath()
    {
        Loaded loaded = Both("""{ "bufferLines": "abc" }""");

        Assert.StartsWith($"Malformed JSON in '{loaded.FullPath}' at line 1, position ", loaded.FromFile.Message, StringComparison.Ordinal);
        Assert.StartsWith("The JSON value could not be converted to System.Int32", loaded.FromFile.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(" Path: ", loaded.FromFile.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("LineNumber", loaded.FromFile.Detail, StringComparison.Ordinal);
        Assert.Equal("/bufferLines", loaded.FromFile.Pointer);
    }

    [Fact]
    public void MalformedJson_Syntax_HasNoPointer()
    {
        Loaded loaded = Both("""{ "bufferLines": }""");

        Assert.StartsWith($"Malformed JSON in '{loaded.FullPath}' at line 1, position ", loaded.FromFile.Message, StringComparison.Ordinal);
        Assert.Null(loaded.FromFile.Pointer);
        Assert.NotEmpty(loaded.FromFile.Detail);
        Assert.DoesNotContain("LineNumber", loaded.FromFile.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void MalformedJson_WrongTypeInsideAnItem_HasPointerInTheDocument()
    {
        // The item is read on its own, so the parser's path is relative to the item; the pointer must still be the document's.
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "x", "log": { "enabled": "yes" } } ] } ] }""");

        Assert.Equal("/groups/0/items/0/log/enabled", loaded.FromFile.Pointer);
    }

    [Fact]
    public void MalformedJson_WrongTypeInsideANestedGroup_HasPointerInTheDocument()
    {
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "items": [ { "name": "n", "items": [ { "name": "c", "program": "x", "stop": { "method": 7 } } ] } ] } ] }""");

        Assert.Equal("/groups/0/items/0/items/0/stop/method", loaded.FromFile.Pointer);
    }

    [Fact]
    public void NullDocument_HasEmptyPointerAndDetail()
    {
        Loaded loaded = Both("null");

        Assert.Equal($"Configuration file '{loaded.FullPath}' contains a JSON null, expected an object.", loaded.FromFile.Message);
        Assert.Equal("contains a JSON null, expected an object.", loaded.FromFile.Detail);
        Assert.Equal(string.Empty, loaded.FromFile.Pointer);
    }

    [Fact]
    public void ConstructorWithoutDetail_UsesMessageAsDetailAndHasNoPointer()
    {
        var ex = new ConfigException("plain");

        Assert.Equal("plain", ex.Detail);
        Assert.Null(ex.Pointer);
    }

    [Fact]
    public void Parse_Bom_IsSkippedLikeTheFile()
    {
        using var dir = new TempDir();
        string json = """{ "groups": [ { "name": "g", "items": [ { "name": "c", "program": "x" } ] } ] }""";
        byte[] withBom = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(json)];
        File.WriteAllBytes(dir.File("cmdr.json"), withBom);
        string full = Path.GetFullPath(dir.File("cmdr.json"));

        CmdrConfig fromFile = ConfigStore.Load(dir.File("cmdr.json"));
        CmdrConfig fromText = ConfigStore.Parse(full, "﻿" + json);
        CmdrConfig fromTextWithoutBom = ConfigStore.Parse(full, json);

        Assert.Equal(ConfigStore.Serialize(fromFile), ConfigStore.Serialize(fromText));
        Assert.Equal(ConfigStore.Serialize(fromFile), ConfigStore.Serialize(fromTextWithoutBom));
    }

    [Fact]
    public void Parse_MissingFile_IsNotRead()
    {
        // The text is the document; the path is never opened, so a path that does not exist is fine.
        using var dir = new TempDir();
        CmdrConfig config = ConfigStore.Parse(dir.File("does-not-exist.json"), """{ "bufferLines": 7 }""");

        Assert.Equal(7, config.BufferLines);
    }

    [Fact]
    public void Parse_Malformed_ThrowsTheSameAsLoad()
    {
        Loaded loaded = Both("""{ "groups": [ { "name": "g", "items": [ { "name": "c" } ] } ] """);

        Assert.Equal(loaded.FromFile.Message, loaded.FromText.Message);
    }
}
