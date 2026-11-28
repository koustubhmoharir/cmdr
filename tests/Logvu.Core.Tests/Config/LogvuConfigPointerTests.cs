using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Logvu.Core.Config;
using Shared.Core;

namespace Logvu.Core.Tests.Config;

/// <summary>
/// The Detail, Pointer and OnKey of each error the loader throws, with the message unchanged. Every row is loaded from a file and from
/// its text (which must agree), and its pointer must resolve in the input: the value it names, or for OnKey the member's key in the
/// object the pointer's parent names.
/// </summary>
public sealed class LogvuConfigPointerTests
{
    private sealed record Loaded(string FullPath, LogvuConfigException Exception);

    /// <summary>A configuration with valid required members, followed by <paramref name="more"/>. A null member is left out.</summary>
    private static string Doc(
        string? logsDirectory = "\"Logs\"",
        string? filePrefix = "\"SheetKraft\"",
        string? fileNamePattern = "\"^SheetKraft(?:[0-9]+)?[.]log$\"",
        params string[] more)
    {
        var members = new List<string>();
        if (logsDirectory is not null)
        {
            members.Add("\"logsDirectory\": " + logsDirectory);
        }

        if (filePrefix is not null)
        {
            members.Add("\"filePrefix\": " + filePrefix);
        }

        if (fileNamePattern is not null)
        {
            members.Add("\"fileNamePattern\": " + fileNamePattern);
        }

        members.AddRange(more);
        return "{\n" + string.Join(",\n", members) + "\n}";
    }

    // Loads the text from a file and from the text. Both must throw the same exception: the message, the detail, the pointer and OnKey.
    private static Loaded Both(string json)
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", json);
        string full = Path.GetFullPath(path);
        LogvuConfigException fromFile = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path));
        LogvuConfigException fromText = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(full, json));
        Assert.Equal(fromFile.Message, fromText.Message);
        Assert.Equal(fromFile.Detail, fromText.Detail);
        Assert.Equal(fromFile.Pointer, fromText.Pointer);
        Assert.Equal(fromFile.OnKey, fromText.OnKey);
        return new Loaded(full, fromFile);
    }

    // Walks the pointer in the input. With onKey the pointer names a member, so its parent must be an object that has the member's key.
    // The input must be JSON; the caller skips this for a null pointer or for input that is not JSON. With absentLeaf the pointer names a
    // member that is absent: its parent must resolve to an object without that key (the editor places such a problem on the parent).
    private static void AssertResolves(string json, string pointer, bool onKey, bool absentLeaf = false)
    {
        if (absentLeaf)
        {
            int slash = pointer.LastIndexOf('/');
            Assert.True(slash >= 0, $"'{pointer}' names no member.");
            string parent = pointer[..slash];
            string leaf = pointer[(slash + 1)..].Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            AssertResolves(json, parent, onKey: false);
            JsonNode? holder = parent.Length == 0
                ? JsonNode.Parse(json)
                : parent[1..].Split('/').Aggregate(JsonNode.Parse(json), (node, segment) => node is JsonArray array
                    ? array[int.Parse(segment, CultureInfo.InvariantCulture)]
                    : node![segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)]);
            Assert.True(holder is JsonObject obj && !obj.ContainsKey(leaf), $"'{pointer}': the member is not absent from its object.");
            return;
        }

        Assert.True(pointer.Length == 0 || pointer[0] == '/', $"'{pointer}' is not a JSON pointer.");
        string[] segments = pointer.Length == 0
            ? []
            : pointer[1..].Split('/').Select(segment => segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)).ToArray();

        JsonNode? current = JsonNode.Parse(json);
        int steps = onKey ? segments.Length - 1 : segments.Length;
        for (int i = 0; i < steps; i++)
        {
            current = current switch
            {
                JsonObject obj when obj.ContainsKey(segments[i]) => obj[segments[i]],
                JsonArray array when int.TryParse(segments[i], NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                    && index < array.Count => array[index],
                _ => throw new Xunit.Sdk.XunitException($"Pointer '{pointer}' does not resolve in the input at segment {i}."),
            };
        }

        if (onKey)
        {
            Assert.True(
                current is JsonObject parent && parent.ContainsKey(segments[^1]),
                $"OnKey pointer '{pointer}': its parent is not an object with the key.");
        }
    }

    public static TheoryData<string, string, string, bool> LoaderErrors()
    {
        var data = new TheoryData<string, string, string, bool>();

        // The document and its required members.
        data.Add("null", "$: expected a JSON object, found null", string.Empty, false);
        data.Add(Doc(logsDirectory: null), "logsDirectory: is required", "/logsDirectory", false);
        data.Add(Doc(logsDirectory: "\"\""), "logsDirectory: must not be empty", "/logsDirectory", false);
        data.Add(Doc(logsDirectory: "\"${input:Name}\""), "logsDirectory: input placeholders are not supported here: '${input:Name}'", "/logsDirectory", false);
        data.Add(Doc(filePrefix: null), "filePrefix: is required", "/filePrefix", false);
        data.Add(Doc(filePrefix: "\"  \""), "filePrefix: must not be empty", "/filePrefix", false);
        data.Add(Doc(fileNamePattern: null), "fileNamePattern: is required", "/fileNamePattern", false);
        data.Add(Doc(fileNamePattern: "\"\""), "fileNamePattern: must not be empty", "/fileNamePattern", false);

        // activeFile, format, timeZone, recentCapacity, minLevel.
        data.Add(Doc(more: "\"activeFile\": \"\""), "activeFile: must not be empty", "/activeFile", false);
        data.Add(Doc(more: "\"activeFile\": \"sub/SheetKraft.log\""), "activeFile: must be a file name, not a path", "/activeFile", false);
        data.Add(Doc(more: "\"activeFile\": \"Other.log\""), "activeFile: 'Other.log' does not start with filePrefix 'SheetKraft'", "/activeFile", false);
        data.Add(Doc(more: "\"activeFile\": \"SheetKraftWeb.log\""), "activeFile: 'SheetKraftWeb.log' does not match fileNamePattern", "/activeFile", false);
        data.Add(Doc(more: "\"format\": \"nonexistent\""), "format: unknown scheme 'nonexistent': not a built-in scheme and not defined under schemes", "/format", false);
        data.Add(Doc(more: "\"timeZone\": \"Mars/Olympus\""), "timeZone: unknown time zone 'Mars/Olympus'", "/timeZone", false);
        data.Add(Doc(more: "\"recentCapacity\": 99"), "recentCapacity: must be between 100 and 1000000, got 99", "/recentCapacity", false);
        data.Add(Doc(more: "\"minLevel\": \"loud\""), "minLevel: unknown level 'loud': expected one of any, trace, debug, info, warn (or warning), error, fatal", "/minLevel", false);

        // columns: an item is a path or an object; the object's members are checked in turn.
        data.Add(Doc(more: "\"columns\": [5]"), "columns[0]: must be a string or an object, found number", "/columns/0", false);
        data.Add(Doc(more: "\"columns\": [\"\"]"), "columns[0]: must not be empty", "/columns/0", false);
        data.Add(Doc(more: "\"columns\": [\"a..b\"]"), "columns[0]: 'a..b' is not a valid path: segments are separated by dots, and each is a name optionally followed by [n] indices", "/columns/0", false);
        data.Add(Doc(more: "\"columns\": [{\"title\": \"x\"}]"), "columns[0].path: is required", "/columns/0/path", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": 5}]"), "columns[0].path: must be a string, found number", "/columns/0/path", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"\"}]"), "columns[0].path: must not be empty", "/columns/0/path", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"title\": \" \"}]"), "columns[0].title: must not be empty", "/columns/0/title", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"title\": 3}]"), "columns[0].title: must be a string, found number", "/columns/0/title", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"width\": \"x\"}]"), $"columns[0].width: must be an integer between {ColumnSpec.MinWidth} and {ColumnSpec.MaxAllowedWidth}", "/columns/0/width", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"width\": 0}]"), $"columns[0].width: must be between {ColumnSpec.MinWidth} and {ColumnSpec.MaxAllowedWidth}, got 0", "/columns/0/width", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"keepEnd\": 1}]"), "columns[0].keepEnd: must be true or false, found number", "/columns/0/keepEnd", false);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"x/y\": 1}]"), "columns[0].x/y: unknown member 'x/y': expected path, title, width or keepEnd", "/columns/0/x~1y", true);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"a.b\": 1}]"), "columns[0].a.b: unknown member 'a.b': expected path, title, width or keepEnd", "/columns/0/a.b", true);
        data.Add(Doc(more: "\"columns\": [{\"path\": \"a\", \"it's\": 1}]"), "columns[0].it's: unknown member 'it's': expected path, title, width or keepEnd", "/columns/0/it's", true);

        // messageFields: each item is a path.
        data.Add(Doc(more: "\"messageFields\": [5]"), "messageFields[0]: must be a string, found number", "/messageFields/0", false);
        data.Add(Doc(more: "\"messageFields\": [\"a..b\"]"), "messageFields[0]: 'a..b' is not a valid path: segments are separated by dots, and each is a name optionally followed by [n] indices", "/messageFields/0", false);

        // schemes.
        const string Header = "\"header\": \"(?<message>.*)\"";
        data.Add(Doc(more: "\"schemes\": [null]"), "schemes[0]: must be an object, not null", "/schemes/0", false);
        data.Add(Doc(more: $"\"schemes\": [{{ {Header} }}]"), "schemes[0].name: is required", "/schemes/0/name", false);
        data.Add(Doc(more: $"\"schemes\": [{{ \"name\": \"auto\", {Header} }}]"), "schemes[0].name: 'auto' is reserved for automatic detection", "/schemes/0/name", false);
        data.Add(Doc(more: $"\"schemes\": [{{ \"name\": \"log4net-core\", {Header} }}]"), "schemes[0].name: 'log4net-core' is the name of a built-in scheme", "/schemes/0/name", false);
        data.Add(Doc(more: $"\"schemes\": [{{ \"name\": \"x\", {Header} }}, {{ \"name\": \"X\", {Header} }}]"), "schemes[1].name: duplicate scheme name 'X'", "/schemes/1/name", false);
        data.Add(Doc(more: "\"schemes\": [{ \"name\": \"x\" }]"), "schemes[0].header: is required", "/schemes/0/header", false);
        data.Add(Doc(more: "\"schemes\": [{ \"name\": \"x\", \"header\": \"\" }]"), "schemes[0].header: must not be empty", "/schemes/0/header", false);
        data.Add(Doc(more: "\"schemes\": [{ \"name\": \"x\", \"header\": \"(?<x>.)\" }]"), "schemes[0].header: must have a named group 'message'", "/schemes/0/header", false);
        data.Add(Doc(more: $"\"schemes\": [{{ \"name\": \"x\", {Header}, \"timeFormats\": [null] }}]"), "schemes[0].timeFormats[0]: must not be null", "/schemes/0/timeFormats/0", false);
        data.Add(Doc(more: $"\"schemes\": [{{ \"name\": \"x\", {Header}, \"timeFormats\": [\" \"] }}]"), "schemes[0].timeFormats[0]: must not be empty", "/schemes/0/timeFormats/0", false);

        // highlights.
        data.Add(Doc(more: "\"highlights\": [null]"), "highlights[0]: must be an object, not null", "/highlights/0", false);
        data.Add(Doc(more: "\"highlights\": [{ \"pattern\": \"a\", \"style\": \"error\" }]"), "highlights[0].field: is required", "/highlights/0/field", false);
        data.Add(Doc(more: "\"highlights\": [{ \"field\": \"f\", \"style\": \"error\" }]"), "highlights[0].pattern: is required", "/highlights/0/pattern", false);
        data.Add(Doc(more: "\"highlights\": [{ \"field\": \"f\", \"pattern\": \"a\" }]"), "highlights[0].style: is required", "/highlights/0/style", false);
        data.Add(Doc(more: "\"highlights\": [{ \"field\": \"f\", \"pattern\": \"a\", \"style\": \"nope\" }]"), "highlights[0].style: unknown style 'nope'", "/highlights/0/style", false);

        // styles: keys that are not plain names, and values.
        data.Add(Doc(more: "\"styles\": { \"\": {} }"), "styles: a style name must not be empty", "/styles/", true);
        data.Add(Doc(more: "\"styles\": { \"  \": {} }"), "styles: a style name must not be empty", "/styles/  ", true);
        data.Add(Doc(more: "\"styles\": { \"error\": {} }"), "styles.error: 'error' is a built-in style name", "/styles/error", true);
        data.Add(Doc(more: "\"styles\": { \"a.b\": {}, \"A.B\": {} }"), "styles.A.B: duplicate style name 'A.B' (names are case-insensitive)", "/styles/A.B", true);
        data.Add(Doc(more: "\"styles\": { \"a/b\": null }"), "styles.a/b: must be an object, not null", "/styles/a~1b", false);
        data.Add(Doc(more: "\"styles\": { \"x\": { \"background\": \"nope\" } }"), "styles.x.background: invalid color 'nope': expected one of the 16 ANSI names (black to brightWhite) or #rrggbb", "/styles/x/background", false);

        // frameworkPrefixes.
        data.Add(Doc(more: "\"frameworkPrefixes\": [null]"), "frameworkPrefixes[0]: must not be null", "/frameworkPrefixes/0", false);
        data.Add(Doc(more: "\"frameworkPrefixes\": [\"\"]"), "frameworkPrefixes[0]: must not be empty: an empty prefix would match every frame", "/frameworkPrefixes/0", false);

        // envScript.
        data.Add(Doc(more: "\"envScript\": { \"args\": [] }"), "envScript.program: is required", "/envScript/program", false);
        data.Add(Doc(more: "\"envScript\": { \"program\": \"a\\u0000\" }"), "envScript.program: must not contain a NUL character", "/envScript/program", false);
        data.Add(Doc(more: "\"envScript\": { \"program\": \"p\", \"args\": [null] }"), "envScript.args[0]: must be a string, not null", "/envScript/args/0", false);
        data.Add(Doc(more: "\"envScript\": { \"program\": \"p\", \"args\": [\"a\\u0000\"] }"), "envScript.args[0]: must not contain a NUL character", "/envScript/args/0", false);
        data.Add(Doc(more: "\"envScript\": { \"program\": \"p\", \"args\": [\"${input:x}\"] }"), "envScript.args[0]: input placeholders are not supported here: '${input:x}'", "/envScript/args/0", false);
        data.Add(Doc(more: "\"envScript\": { \"program\": \"p\", \"cwd\": \"a\\u0000\" }"), "envScript.cwd: must not contain a NUL character", "/envScript/cwd", false);
        data.Add(Doc(more: "\"envScript\": { \"program\": \"p\", \"timeoutSeconds\": 0 }"), "envScript.timeoutSeconds: must be greater than 0, got 0", "/envScript/timeoutSeconds", false);

        return data;
    }

    [Theory]
    [MemberData(nameof(LoaderErrors))]
    public void Error_has_its_detail_pointer_and_OnKey(string json, string detail, string pointer, bool onKey)
    {
        Loaded loaded = Both(json);

        Assert.Equal($"Configuration file '{loaded.FullPath}': {detail}", loaded.Exception.Message);
        Assert.Equal(detail, loaded.Exception.Detail);
        Assert.Equal(pointer, loaded.Exception.Pointer);
        Assert.Equal(onKey, loaded.Exception.OnKey);
        AssertResolves(json, pointer, onKey, absentLeaf: detail.EndsWith(": is required", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("logsDirectory", "/logsDirectory")]
    [InlineData("filePrefix", "/filePrefix")]
    [InlineData("fileNamePattern", "/fileNamePattern")]
    public void Explicit_null_required_member_is_reported_on_the_member(string member, string pointer)
    {
        string json = member switch
        {
            "logsDirectory" => Doc(logsDirectory: "null"),
            "filePrefix" => Doc(filePrefix: "null"),
            _ => Doc(fileNamePattern: "null"),
        };

        Loaded loaded = Both(json);

        Assert.Equal($"{member}: is required", loaded.Exception.Detail);
        Assert.Equal(pointer, loaded.Exception.Pointer);
        AssertResolves(json, pointer, onKey: false);
    }

    [Theory]
    [InlineData("a.b", "/styles/a.b/foreground")]
    [InlineData("a/b", "/styles/a~1b/foreground")]
    [InlineData("a~b", "/styles/a~0b/foreground")]
    [InlineData("a~1b", "/styles/a~01b/foreground")]
    [InlineData("a[0]", "/styles/a[0]/foreground")]
    [InlineData("it's", "/styles/it's/foreground")]
    [InlineData("x']y", "/styles/x']y/foreground")]
    [InlineData("$.a", "/styles/$.a/foreground")]
    [InlineData(" spaced ", "/styles/ spaced /foreground")]
    public void Style_names_with_special_characters_are_escaped_in_the_pointer(string name, string pointer)
    {
        string json = Doc(more: "\"styles\": { \"" + name + "\": { \"foreground\": \"nope\" } }");

        Loaded loaded = Both(json);

        Assert.Equal($"styles.{name}.foreground: invalid color 'nope': expected one of the 16 ANSI names (black to brightWhite) or #rrggbb", loaded.Exception.Detail);
        Assert.Equal(pointer, loaded.Exception.Pointer);
        Assert.False(loaded.Exception.OnKey);
        AssertResolves(json, pointer, onKey: false);
    }

    [Fact]
    public void Duplicate_style_name_with_special_characters_is_reported_on_its_key()
    {
        string json = Doc(more: "\"styles\": { \"x/y.z\": {}, \"X/Y.Z\": {} }");

        Loaded loaded = Both(json);

        Assert.Equal("styles.X/Y.Z: duplicate style name 'X/Y.Z' (names are case-insensitive)", loaded.Exception.Detail);
        Assert.Equal("/styles/X~1Y.Z", loaded.Exception.Pointer);
        Assert.True(loaded.Exception.OnKey);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: true);
    }

    [Fact]
    public void Empty_style_name_is_reported_on_its_key_with_its_name_in_the_pointer()
    {
        string json = Doc(more: "\"styles\": { \"~\": {} , \"\": {} }");

        Loaded loaded = Both(json);

        Assert.Equal("styles: a style name must not be empty", loaded.Exception.Detail);
        Assert.Equal("/styles/", loaded.Exception.Pointer);
        Assert.True(loaded.Exception.OnKey);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: true);
    }

    [Theory]
    [InlineData("fileNamePattern", "\"^(SheetKraft\"", "/fileNamePattern")]
    [InlineData("fileNamePattern", "\"a)(?:\"", "/fileNamePattern")]
    public void Invalid_file_name_pattern_is_reported_on_its_member(string member, string value, string pointer)
    {
        string json = Doc(fileNamePattern: value);

        Loaded loaded = Both(json);

        Assert.StartsWith($"{member}: not a valid regular expression: ", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Equal(pointer, loaded.Exception.Pointer);
        Assert.False(loaded.Exception.OnKey);
        AssertResolves(json, pointer, onKey: false);
    }

    [Fact]
    public void Invalid_scheme_header_is_reported_on_the_header()
    {
        string json = Doc(more: "\"schemes\": [{ \"name\": \"x\", \"header\": \"(\" }]");

        Loaded loaded = Both(json);

        Assert.StartsWith("schemes[0].header: not a valid regular expression: ", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Equal("/schemes/0/header", loaded.Exception.Pointer);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }

    [Fact]
    public void Invalid_highlight_pattern_is_reported_on_the_pattern()
    {
        string json = Doc(more: "\"highlights\": [{ \"field\": \"f\", \"pattern\": \"(\", \"style\": \"error\" }]");

        Loaded loaded = Both(json);

        Assert.StartsWith("highlights[0].pattern: not a valid regular expression: ", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Equal("/highlights/0/pattern", loaded.Exception.Pointer);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }

    [Fact]
    public void Malformed_placeholder_in_logs_directory_is_reported_on_the_member()
    {
        string json = Doc(logsDirectory: "\"${\"");

        Loaded loaded = Both(json);

        Assert.StartsWith("logsDirectory: ", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Equal("/logsDirectory", loaded.Exception.Pointer);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }

    [Fact]
    public void Wrong_type_member_is_reported_by_the_parser_at_the_member()
    {
        // A value of the wrong type is reported by the parser at its member.
        string json = Doc(logsDirectory: "5");

        Loaded loaded = Both(json);

        Assert.StartsWith("The JSON value could not be converted to System.String", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Path:", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Equal("/logsDirectory", loaded.Exception.Pointer);
        Assert.False(loaded.Exception.OnKey);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }

    [Fact]
    public void Wrong_type_in_a_nested_member_is_reported_on_the_nested_member()
    {
        string json = Doc(more: "\"recentCapacity\": \"many\"");

        Loaded loaded = Both(json);

        Assert.Equal("/recentCapacity", loaded.Exception.Pointer);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }

    [Fact]
    public void Syntax_error_has_the_parser_detail_without_the_position()
    {
        // The input is not JSON, so the pointer cannot be resolved in it; only the detail and the message's shape are checked here.
        string json = "{ \"logsDirectory\": \"Logs\" \"filePrefix\": \"x\" }";

        Loaded loaded = Both(json);

        Assert.StartsWith($"Malformed JSON in '{loaded.FullPath}' at line 1, position ", loaded.Exception.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(loaded.Exception.Detail));
        Assert.DoesNotContain("position", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Contains(loaded.Exception.Detail + " (path: ", loaded.Exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Null_document_has_the_root_pointer_and_resolves_to_the_root()
    {
        Loaded loaded = Both("null");

        Assert.Equal("$: expected a JSON object, found null", loaded.Exception.Detail);
        Assert.Equal(string.Empty, loaded.Exception.Pointer);
        AssertResolves("null", string.Empty, onKey: false);
    }

    [Fact]
    public void Unreadable_path_has_no_pointer()
    {
        using var dir = new ConfigTestDirectory();

        // A directory cannot be read as a file, so the read fails; the text form has no read.
        LogvuConfigException ex = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(dir.Path));

        Assert.StartsWith("Could not read configuration file '", ex.Message, StringComparison.Ordinal);
        Assert.Equal(ex.Message, ex.Detail);
        Assert.Null(ex.Pointer);
        Assert.False(ex.OnKey);
    }

    [Fact]
    public void Invalid_path_has_no_pointer()
    {
        string json = Doc();

        LogvuConfigException fromText = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read("bad\0path.json", json));
        LogvuConfigException fromFile = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read("bad\0path.json"));

        Assert.StartsWith("Invalid configuration path 'bad", fromText.Message, StringComparison.Ordinal);
        Assert.Equal(fromFile.Message, fromText.Message);
        Assert.Equal(fromText.Message, fromText.Detail);
        Assert.Null(fromText.Pointer);
    }

    [Fact]
    public void Unknown_top_level_member_is_reported_at_the_member_the_parser_names()
    {
        // With UnmappedMemberHandling.Disallow the parser's path names the unknown member itself (not its parent object), so the pointer
        // is the member's value. OnKey is not set for parser errors: the parser does not say which of its errors is an unknown member.
        string json = Doc(more: "\"bogus\": 1");

        Loaded loaded = Both(json);

        Assert.Contains("bogus", loaded.Exception.Message, StringComparison.Ordinal);
        Assert.Equal("/bogus", loaded.Exception.Pointer);
        Assert.False(loaded.Exception.OnKey);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }

    [Fact]
    public void Directory_that_cannot_be_resolved_is_reported_on_envScript_cwd()
    {
        // On Linux no path text that passes the NUL check fails to resolve, so this site only runs on Windows, where a character such as
        // '<' is illegal in a path. Not verified on Windows from the development container: it is for the Windows run.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string json = Doc(more: "\"envScript\": { \"program\": \"p\", \"cwd\": \"a<b\" }");

        Loaded loaded = Both(json);

        Assert.StartsWith("envScript.cwd: not a valid directory path: ", loaded.Exception.Detail, StringComparison.Ordinal);
        Assert.Equal("/envScript/cwd", loaded.Exception.Pointer);
        AssertResolves(json, loaded.Exception.Pointer!, onKey: false);
    }
}
