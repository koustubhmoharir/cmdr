using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Logvu.Core.Config;
using Logvu.Core.Parsing;
using Shared.Core;

namespace Logvu.Core.Tests.Config;

/// <summary>
/// logvu's configuration schema (<c>schemas/logvu-config.schema.json</c>, copied to the test output). Three oracles keep it in step with
/// the loader: the source-generated JSON metadata of the document types (drift), the loader's own name tables and enums (drift), and the
/// loader itself on a corpus of samples (agreement). The schema is compiled and evaluated by cfgedit's own engine, which is the one that
/// reads it in the editor. The loader is <see cref="LogvuConfigFile.Read(string)"/>: it validates the whole file and runs nothing.
/// </summary>
public class LogvuConfigSchemaTests
{
    private static readonly JsonObject SchemaRoot =
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "logvu-config.schema.json")))!;

    private static readonly JsonSchemaSet Schema =
        JsonSchemaSet.Load(new Uri(LogvuConfigSchemaUri), new SchemaResolver([new EmbeddedSchemaSource()]));

    private const string LogvuConfigSchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/logvu-config.schema.json";

    // ---- Drift: schema against the source-generated metadata ----------------------------------------------------------------------

    [Fact]
    public void LogvuConfigDocument_matches_the_root_of_the_schema()
    {
        AssertObjectMatches(typeof(LogvuConfigDocument), SchemaRoot);
    }

    [Fact]
    public void EnvScriptDocument_matches_the_envScript_definition()
    {
        AssertObjectMatches(typeof(EnvScriptDocument), Definition("envScript"));
    }

    [Fact]
    public void SchemeDocument_matches_the_scheme_definition()
    {
        AssertObjectMatches(typeof(SchemeDocument), Definition("scheme"));
    }

    [Fact]
    public void HighlightDocument_matches_the_highlight_definition()
    {
        AssertObjectMatches(typeof(HighlightDocument), Definition("highlight"));
    }

    [Fact]
    public void StyleDocument_matches_the_style_definition()
    {
        AssertObjectMatches(typeof(StyleDocument), Definition("style"));
    }

    [Fact]
    public void A_column_object_has_the_four_members_the_loader_reads()
    {
        JsonObject column = Definition("columnObject");
        JsonObject properties = column["properties"]!.AsObject();

        Assert.Equal(new[] { "keepEnd", "path", "title", "width" }, properties.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Contains("string", TypesOf(properties["title"]!.AsObject()));
        Assert.Contains("integer", TypesOf(properties["width"]!.AsObject()));
        Assert.Contains("boolean", TypesOf(properties["keepEnd"]!.AsObject()));
        Assert.Equal(new[] { "path" }, Required(column));
    }

    [Fact]
    public void Columns_and_message_fields_are_arrays_of_the_items_the_loader_accepts()
    {
        JsonObject properties = SchemaRoot["properties"]!.AsObject();

        Assert.Equal("#/definitions/column", Ref(properties["columns"]!["items"]!.AsObject()));
        Assert.Equal("#/definitions/jsonPath", Ref(properties["messageFields"]!["items"]!.AsObject()));
        Assert.Equal("#/definitions/style", Ref(properties["styles"]!["additionalProperties"]!.AsObject()));
        Assert.Equal("#/definitions/scheme", Ref(properties["schemes"]!["items"]!.AsObject()));
        Assert.Equal("#/definitions/highlight", Ref(properties["highlights"]!["items"]!.AsObject()));
    }

    [Fact]
    public void The_column_items_are_a_oneOf_of_a_titled_path_and_a_titled_column_object()
    {
        JsonArray branches = Definition("column")["oneOf"]!.AsArray();

        Assert.Equal(2, branches.Count);
        Assert.Equal("Path", branches[0]!["title"]!.GetValue<string>());
        Assert.Equal("Column with options", branches[1]!["title"]!.GetValue<string>());
        Assert.Equal("#/definitions/jsonPath", Ref(branches[0]!["allOf"]![0]!.AsObject()));
        Assert.Equal("#/definitions/columnObject", Ref(branches[1]!["allOf"]![0]!.AsObject()));
    }

    // The loader's name sets are read from the loader itself (private tables by reflection), and compared with the schema's enums (the
    // canonical spellings, for completion) and its case-insensitive patterns (every spelling the loader accepts).

    [Fact]
    public void The_minLevel_names_are_the_loader_table_with_any_and_cover_every_level_but_unknown()
    {
        (string Name, LogLevel Level)[] table = LoaderMinLevelNames();

        string[] expected = table.Select(t => t.Name).Append("any").OrderBy(n => n, StringComparer.Ordinal).ToArray();
        JsonObject minLevel = Property("minLevel");
        Assert.Equal(expected, EnumOf(minLevel["anyOf"]![1]!.AsObject()).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(
            Enum.GetValues<LogLevel>().Where(level => level != LogLevel.Unknown).OrderBy(level => level),
            table.Select(t => t.Level).Distinct().OrderBy(level => level));

        string pattern = minLevel["anyOf"]![2]!["pattern"]!.GetValue<string>();
        AssertCaseInsensitiveMatch(pattern, expected);
        Assert.DoesNotMatch(pattern, "warnings");
        Assert.DoesNotMatch(pattern, "fatal2");
    }

    [Fact]
    public void The_built_in_style_names_are_the_loader_list_in_the_highlight_enum_and_reserved_in_styles()
    {
        string[] builtIn = LogvuConfig.BuiltInStyles.ToArray();

        Assert.Equal(builtIn, EnumOf(Definition("highlight")["properties"]!["style"]!["anyOf"]![0]!.AsObject()));
        string pattern = Property("styles")["propertyNames"]!["not"]!["pattern"]!.GetValue<string>();
        AssertCaseInsensitiveMatch(pattern, builtIn);
        Assert.DoesNotMatch(pattern, "warn");
    }

    [Fact]
    public void The_colour_names_are_the_ANSI_enum_in_camel_case_and_matched_in_any_case()
    {
        string[] names = Enum.GetNames<AnsiColor>().Select(LowerFirst).ToArray();
        JsonArray branches = Definition("color")["anyOf"]!.AsArray();

        Assert.Equal(names, EnumOf(branches[1]!.AsObject()));
        AssertCaseInsensitiveMatch(branches[2]!["pattern"]!.GetValue<string>(), names);
    }

    [Fact]
    public void The_built_in_scheme_names_are_the_loader_list_with_auto_in_format_and_reserved_in_scheme_names()
    {
        string[] builtIn = BuiltInSchemes.All.Select(scheme => scheme.Name).ToArray();
        string[] withAuto = new[] { "auto" }.Concat(builtIn).ToArray();

        Assert.Equal(withAuto, EnumOf(Property("format")["anyOf"]![1]!.AsObject()));
        string pattern = Definition("scheme")["properties"]!["name"]!["not"]!["pattern"]!.GetValue<string>();
        AssertCaseInsensitiveMatch(pattern, withAuto);
        Assert.DoesNotMatch(pattern, "custom");
    }

    [Fact]
    public void Numeric_bounds_and_defaults_are_the_loader_constants()
    {
        JsonObject recent = Property("recentCapacity");
        Assert.Equal(LogvuConfig.MinRecentCapacity, recent["minimum"]!.GetValue<int>());
        Assert.Equal(LogvuConfig.MaxRecentCapacity, recent["maximum"]!.GetValue<int>());
        Assert.Equal(LogvuConfig.DefaultRecentCapacity, recent["default"]!.GetValue<int>());

        JsonObject width = Definition("columnObject")["properties"]!["width"]!.AsObject();
        Assert.Equal(ColumnSpec.MinWidth, width["minimum"]!.GetValue<int>());
        Assert.Equal(ColumnSpec.MaxAllowedWidth, width["maximum"]!.GetValue<int>());
        Assert.Equal(ColumnSpec.DefaultMaxWidth, width["default"]!.GetValue<int>());

        Assert.Equal(LogvuConfig.DefaultMinLevel.ToString().ToLowerInvariant(), Property("minLevel")["default"]!.GetValue<string>());
    }

    [Fact]
    public void The_schema_declares_its_id_and_draft_07()
    {
        Assert.Equal("http://json-schema.org/draft-07/schema#", SchemaRoot["$schema"]!.GetValue<string>());
        Assert.Equal(LogvuConfigSchemaUri, SchemaRoot["$id"]!.GetValue<string>());
    }

    [Fact]
    public void The_schema_has_a_schema_member_at_the_top_level_that_is_a_string_or_null()
    {
        Assert.Equal(new[] { "null", "string" }, TypesOf(Property("$schema")).OrderBy(t => t, StringComparer.Ordinal));
    }

    [Fact]
    public void Every_object_of_the_schema_forbids_unknown_members()
    {
        foreach ((string path, JsonObject node) in ObjectsWithProperties(SchemaRoot, "#"))
        {
            Assert.True(node["additionalProperties"] is JsonValue { } flag && flag.GetValue<bool>() == false, $"{path} allows unknown members");
        }
    }

    [Fact]
    public void Every_property_of_the_schema_has_a_description()
    {
        foreach ((string path, JsonObject node) in ObjectsWithProperties(SchemaRoot, "#"))
        {
            foreach (KeyValuePair<string, JsonNode?> property in node["properties"]!.AsObject())
            {
                Assert.True(property.Value?["description"] is JsonValue, $"{path}/properties/{property.Key} has no description");
            }
        }
    }

    // ---- Agreement: the loader against the schema --------------------------------------------------------------------------------
    //
    // The oracle is LogvuConfigFile.Read on the file: it parses and validates everything, and runs nothing (no envScript, no
    // logsDirectory expansion). A file is accepted when it reads. The schema is judged by cfgedit's evaluator. Every row is one whose
    // verdict both must give. The rules the schema cannot state are not in these rows: each has its own pinned row in
    // Known_differences, where the loader refuses a file that the schema accepts (see the comments there).

    private const string Base = """ "logsDirectory": "Logs", "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" """;

    /// <summary>A file with the three required members, plus <paramref name="members"/> (written with a leading space).</summary>
    private static string Doc(string members = "")
    {
        string tail = members.Trim().Length == 0 ? "" : ", " + members.Trim();
        return "{" + Base + tail + " }";
    }

    public static TheoryData<string, bool> Corpus() => new()
    {
        // Documents and the members every file has.
        { "{}", false },
        { "[]", false },
        { "null", false },
        { Doc(), true },
        { Doc("""  "$schema": "https://example.test/logvu.schema.json" """), true },
        { Doc("""  "$schema": null """), true },
        { Doc("""  "$schema": 1 """), false },
        { Doc("""  "$schema": ["x"] """), false },
        { Doc("""  "unknown": 1 """), false },
        { """{ "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": null, "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": "Logs", "filePrefix": null, "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": "Logs", "filePrefix": "SheetKraft", "fileNamePattern": null }""", false },
        { """{ "logsDirectory": "Logs", "filePrefix": "SheetKraft", "fileNamePattern": "" }""", false },

        // logsDirectory, filePrefix, fileNamePattern: required and not blank.
        { """{ "logsDirectory": "", "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": "  ", "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": "../Logs", "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", true },
        { """{ "logsDirectory": "${env:SK_ARTIFACTS}/Logs", "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", true },
        { """{ "logsDirectory": "$${literal}", "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", true },
        { """{ "logsDirectory": 5, "filePrefix": "SheetKraft", "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": "Logs", "filePrefix": "", "fileNamePattern": "^SheetKraft[.]log$" }""", false },
        { """{ "logsDirectory": "Logs", "filePrefix": "   ", "fileNamePattern": "^SheetKraft[.]log$" }""", false },

        // activeFile: a file name that starts with filePrefix and matches fileNamePattern (the last two are not stated: see Known_differences).
        { Doc("""  "activeFile": "SheetKraft.log" """), true },
        { Doc("""  "activeFile": null """), true },
        { Doc("""  "activeFile": "" """), false },
        { Doc("""  "activeFile": "   " """), false },
        { Doc("""  "activeFile": 3 """), false },
        { Doc("""  "activeFile": "sub/SheetKraft.log" """), false },
        { Doc("""  "activeFile": "/SheetKraft.log" """), false },
        { Doc("""  "activeFile": "SheetKraft/" """), false },

        // format: auto, a built-in scheme (any case), or a configured one.
        { Doc("""  "format": "auto" """), true },
        { Doc("""  "format": "AUTO" """), true },
        { Doc("""  "format": "log4net-core" """), true },
        { Doc("""  "format": "Serilog-JSON" """), true },
        { Doc("""  "format": "slog-json" """), true },
        { Doc("""  "format": null """), true },
        { Doc("""  "format": "" """), false },
        { Doc("""  "format": "   " """), false },
        { Doc("""  "format": 5 """), false },

        // timeZone: local or utc (any case), or a system time zone id (not sampled: the ids depend on the machine).
        { Doc("""  "timeZone": "local" """), true },
        { Doc("""  "timeZone": "UTC" """), true },
        { Doc("""  "timeZone": null """), true },
        { Doc("""  "timeZone": "" """), false },
        { Doc("""  "timeZone": 5 """), false },

        // recentCapacity: an integer from 100 to 1000000.
        { Doc("""  "recentCapacity": 100 """), true },
        { Doc("""  "recentCapacity": 1000000 """), true },
        { Doc("""  "recentCapacity": 20000 """), true },
        { Doc("""  "recentCapacity": null """), true },
        { Doc("""  "recentCapacity": 99 """), false },
        { Doc("""  "recentCapacity": 1000001 """), false },
        { Doc("""  "recentCapacity": 0 """), false },
        { Doc("""  "recentCapacity": "5" """), false },
        { Doc("""  "recentCapacity": 1.5 """), false },

        // minLevel: a level name in any case, any, or null (the default).
        { Doc("""  "minLevel": "info" """), true },
        { Doc("""  "minLevel": "WARNING" """), true },
        { Doc("""  "minLevel": "Warn" """), true },
        { Doc("""  "minLevel": "Any" """), true },
        { Doc("""  "minLevel": "fatal" """), true },
        { Doc("""  "minLevel": "Trace" """), true },
        { Doc("""  "minLevel": null """), true },
        { Doc("""  "minLevel": "verbose" """), false },
        { Doc("""  "minLevel": "" """), false },
        { Doc("""  "minLevel": "information" """), false },
        { Doc("""  "minLevel": 5 """), false },

        // schemes: name, header (a regular expression, not checked here), and timeFormats.
        { Doc("""  "schemes": [] """), true },
        { Doc("""  "schemes": null """), true },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<message>.*)" } ] """), true },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<message>.*)", "timeFormats": ["yyyy-MM-dd HH:mm:ss"] } ] """), true },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<message>.*)", "timeFormats": null } ] """), true },
        { Doc("""  "schemes": [ null ] """), false },
        { Doc("""  "schemes": [ { "name": "auto", "header": "(?<message>.*)" } ] """), false },
        { Doc("""  "schemes": [ { "name": "AUTO", "header": "(?<message>.*)" } ] """), false },
        { Doc("""  "schemes": [ { "name": "log4net-core", "header": "(?<message>.*)" } ] """), false },
        { Doc("""  "schemes": [ { "name": "LOG4NET-CORE", "header": "(?<message>.*)" } ] """), false },
        { Doc("""  "schemes": [ { "name": "", "header": "(?<message>.*)" } ] """), false },
        { Doc("""  "schemes": [ { "header": "(?<message>.*)" } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom" } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "" } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "   " } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom", "header": 3 } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<message>.*)", "timeFormats": [null] } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<message>.*)", "timeFormats": ["  "] } ] """), false },
        { Doc("""  "schemes": [ { "name": "Custom", "headr": "(?<message>.*)" } ] """), false },

        // highlights: field, pattern and style, all required and not blank.
        { Doc("""  "highlights": [] """), true },
        { Doc("""  "highlights": null """), true },
        { Doc("""  "highlights": [ null ] """), false },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x", "style": "error" } ] """), true },
        { Doc("""  "highlights": [ { "field": "Properties.SourceContext", "pattern": "x", "style": "ERROR" } ] """), true },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x", "style": "deploy" } ], "styles": { "deploy": {} } """), true },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x" } ] """), false },
        { Doc("""  "highlights": [ { "field": "", "pattern": "x", "style": "error" } ] """), false },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "  ", "style": "error" } ] """), false },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x", "style": "" } ] """), false },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x", "style": 3 } ] """), false },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x", "style": "error", "bold": true } ] """), false },

        // styles: names that are not blank nor built-in (any case); a style is an object; colours and attributes.
        { Doc("""  "styles": {} """), true },
        { Doc("""  "styles": null """), true },
        { Doc("""  "styles": { "deploy": {} } """), true },
        { Doc("""  "styles": { "Warn": {} } """), true },
        { Doc("""  "styles": { "deploy": null } """), false },
        { Doc("""  "styles": { "error": {} } """), false },
        { Doc("""  "styles": { "ERROR": {} } """), false },
        { Doc("""  "styles": { "Warning": { "bold": true } } """), false },
        { Doc("""  "styles": { "": {} } """), false },
        { Doc("""  "styles": { "  ": {} } """), false },
        { Doc("""  "styles": { "deploy": { "foreground": "red", "background": "brightCyan", "bold": true, "italic": false, "underline": null } } """), true },
        { Doc("""  "styles": { "deploy": { "foreground": "BRIGHTCYAN" } } """), true },
        { Doc("""  "styles": { "deploy": { "foreground": "#ff8800", "background": "#FF8800" } } """), true },
        { Doc("""  "styles": { "deploy": { "foreground": null, "background": null } } """), true },
        { Doc("""  "styles": { "deploy": { "foreground": "#ff880" } } """), false },
        { Doc("""  "styles": { "deploy": { "foreground": "#gggggg" } } """), false },
        { Doc("""  "styles": { "deploy": { "foreground": "#ff0000\n" } } """), false },
        { Doc("""  "styles": { "deploy": { "foreground": "purple" } } """), false },
        { Doc("""  "styles": { "deploy": { "foreground": 5 } } """), false },
        { Doc("""  "styles": { "deploy": { "bold": "yes" } } """), false },
        { Doc("""  "styles": { "deploy": { "color": "red" } } """), false },

        // frameworkPrefixes: each a non-empty string; a blank one is not empty.
        { Doc("""  "frameworkPrefixes": [] """), true },
        { Doc("""  "frameworkPrefixes": null """), true },
        { Doc("""  "frameworkPrefixes": ["System.", "Microsoft."] """), true },
        { Doc("""  "frameworkPrefixes": ["  "] """), true },
        { Doc("""  "frameworkPrefixes": [""] """), false },
        { Doc("""  "frameworkPrefixes": [null] """), false },

        // columns: a path string or an object with a required path; the path grammar with its index range.
        { Doc("""  "columns": ["status"] """), true },
        { Doc("""  "columns": ["req.path", { "path": "err.attrs[0].code" }] """), true },
        { Doc("""  "columns": null """), true },
        { Doc("""  "columns": [null] """), false },
        { Doc("""  "columns": [5] """), false },
        { Doc("""  "columns": [""] """), false },
        { Doc("""  "columns": ["  "] """), false },
        { Doc("""  "columns": [{}] """), false },
        { Doc("""  "columns": [{ "path": null }] """), false },
        { Doc("""  "columns": [{ "path": "status", "width": 1 }] """), true },
        { Doc("""  "columns": [{ "path": "status", "width": 200 }] """), true },
        { Doc("""  "columns": [{ "path": "status", "width": null }] """), true },
        { Doc("""  "columns": [{ "path": "status", "width": 0 }] """), false },
        { Doc("""  "columns": [{ "path": "status", "width": 201 }] """), false },
        { Doc("""  "columns": [{ "path": "status", "width": "30" }] """), false },
        { Doc("""  "columns": [{ "path": "status", "title": "Status" }] """), true },
        { Doc("""  "columns": [{ "path": "status", "title": null }] """), true },
        { Doc("""  "columns": [{ "path": "status", "title": "" }] """), false },
        { Doc("""  "columns": [{ "path": "status", "title": "  " }] """), false },
        { Doc("""  "columns": [{ "path": "logger", "keepEnd": true }] """), true },
        { Doc("""  "columns": [{ "path": "logger", "keepEnd": null }] """), true },
        { Doc("""  "columns": [{ "path": "logger", "keepEnd": "yes" }] """), false },
        { Doc("""  "columns": [{ "path": "logger", "color": "red" }] """), false },
        { Doc("""  "columns": [{ "path": "" }] """), false },
        { Doc("""  "columns": [{ "path": "a b" }] """), true },
        { Doc("""  "columns": [{ "path": "a..b" }] """), false },
        { Doc("""  "columns": ["a."] """), false },
        { Doc("""  "columns": [".a"] """), false },
        { Doc("""  "columns": ["items[0]"] """), true },
        { Doc("""  "columns": ["[0]"] """), true },
        { Doc("""  "columns": ["a.[0]"] """), true },
        { Doc("""  "columns": ["a[1][2]"] """), true },
        { Doc("""  "columns": ["a[00]"] """), true },
        { Doc("""  "columns": ["a[2147483647]"] """), true },
        { Doc("""  "columns": ["a[2147483648]"] """), false },
        { Doc("""  "columns": ["a[99999999999]"] """), false },
        { Doc("""  "columns": ["a[]"] """), false },
        { Doc("""  "columns": ["a[0"] """), false },
        { Doc("""  "columns": ["a[-1]"] """), false },
        { Doc("""  "columns": ["a[ 1]"] """), false },
        { Doc("""  "columns": ["a[1]b"] """), false },
        { Doc("""  "columns": ["[]"] """), false },
        { Doc("""  "columns": ["a]"] """), true },

        // messageFields: JSON paths, each a string.
        { Doc("""  "messageFields": ["status", "req.path"] """), true },
        { Doc("""  "messageFields": null """), true },
        { Doc("""  "messageFields": [5] """), false },
        { Doc("""  "messageFields": [null] """), false },
        { Doc("""  "messageFields": [""] """), false },
        { Doc("""  "messageFields": ["a..b"] """), false },

        // envScript: program (required, not blank, no NUL), args (strings, no NUL), cwd, timeoutSeconds above 0.
        { Doc("""  "envScript": { "program": "pwsh", "args": ["-File", "${configDir}/s.ps1"] } """), true },
        { Doc("""  "envScript": { "program": "pwsh", "args": ["${env:SK}", "$${literal}"], "cwd": "scripts", "timeoutSeconds": 5 } """), true },
        { Doc("""  "envScript": null """), true },
        { Doc("""  "envScript": {} """), false },
        { Doc("""  "envScript": { "program": null } """), false },
        { Doc("""  "envScript": { "program": "" } """), false },
        { Doc("""  "envScript": { "program": "  " } """), false },
        { Doc("""  "envScript": { "program": "p\u0000" } """), false },
        { Doc("""  "envScript": { "program": "p", "args": null } """), true },
        { Doc("""  "envScript": { "program": "p", "args": [null] } """), false },
        { Doc("""  "envScript": { "program": "p", "args": "x" } """), false },
        { Doc("""  "envScript": { "program": "p", "args": ["a\u0000"] } """), false },
        { Doc("""  "envScript": { "program": "p", "cwd": "a\u0000" } """), false },
        { Doc("""  "envScript": { "program": "p", "cwd": "" } """), true },
        { Doc("""  "envScript": { "program": "p", "cwd": null } """), true },
        { Doc("""  "envScript": { "program": "p", "cwd": 5 } """), false },
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": null } """), true },
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": 1 } """), true },
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": 0 } """), false },
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": 1.5 } """), false },
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": -1 } """), false },
        { Doc("""  "envScript": { "program": "p", "rerun": "once" } """), false },
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void The_loader_and_the_schema_agree_on_each_sample(string sample, bool valid)
    {
        Assert.Equal(valid, LoaderAccepts(sample));
        Assert.Equal(valid, SchemaAccepts(sample).IsValid);
    }

    // The rules a schema cannot state. Each sample is refused by the loader for that rule alone and accepted by the schema, which is
    // the difference that stays (the loader's message is the one the rule gives). The rule is named in the sample's comment.
    public static TheoryData<string, string> Known_differences() => new()
    {
        // JSON Schema's "integer" takes 1.0 as an integer; the loader's int reader does not. A schema cannot tell them apart.
        { Doc("""  "recentCapacity": 100.0 """), "Malformed JSON" },
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": 1.0 } """), "Malformed JSON" },

        // The loader's int32 range. The schema has no upper bound for timeoutSeconds, so a value past int32 is accepted by the schema.
        { Doc("""  "envScript": { "program": "p", "timeoutSeconds": 3000000000 } """), "Malformed JSON" },

        // Regular expressions: .NET syntax, which only .NET can check. The schema states no regex rule.
        { """{ "logsDirectory": "Logs", "filePrefix": "SheetKraft", "fileNamePattern": "(" }""", "not a valid regular expression" },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<time>x)" } ] """), "must have a named group 'message'" },
        { Doc("""  "schemes": [ { "name": "Custom", "header": "(?<message>" } ] """), "not a valid regular expression" },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "[", "style": "error" } ] """), "not a valid regular expression" },

        // Time zone ids: the system's list, not a schema rule. The loader also refuses a blank id, which the schema does not.
        { Doc("""  "timeZone": "Mars/Olympus" """), "unknown time zone" },
        { Doc("""  "timeZone": "  " """), "unknown time zone" },

        // Names that refer to other members or to the built-in list of the loader's own run: a scheme or style must be defined.
        { Doc("""  "format": "nonexistent" """), "unknown scheme" },
        { Doc("""  "highlights": [ { "field": "message", "pattern": "x", "style": "nope" } ] """), "unknown style" },
        { Doc("""  "schemes": [ { "name": "a", "header": "(?<message>.*)" }, { "name": "A", "header": "(?<message>.*)" } ] """), "duplicate scheme name" },
        { Doc("""  "styles": { "deploy": {}, "DEPLOY": {} } """), "duplicate style name" },

        // Members that depend on each other: activeFile must start with filePrefix and match fileNamePattern.
        { Doc("""  "activeFile": "Other.log" """), "does not start with filePrefix" },
        { Doc("""  "activeFile": "SheetKraftWeb.log" """), "does not match fileNamePattern" },

        // Placeholders: the syntax is the shared one of Placeholders (malformed, unknown, and input placeholders are refused).
        { Doc("""  "logsDirectory": "${PATH}" """), "unknown placeholder" },
        { Doc("""  "logsDirectory": "${input:x}" """), "input placeholders are not supported" },
        { Doc("""  "envScript": { "program": "p", "args": ["${input:x}"] } """), "input placeholders are not supported" },
    };

    [Theory]
    [MemberData(nameof(Known_differences))]
    public void Known_differences_are_refused_by_the_loader_and_accepted_by_the_schema(string sample, string loaderMessage)
    {
        string? error = LoaderError(sample);

        Assert.NotNull(error);
        Assert.Contains(loaderMessage, error, StringComparison.Ordinal);
        Assert.True(SchemaAccepts(sample).IsValid);
    }

    // The loader's message for a non-string $schema is a configuration error with the file and the position, like any type error.
    [Fact]
    public void A_non_string_schema_reference_is_a_configuration_error_with_the_file_and_position()
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", "{\n  \"$schema\": 1,\n  \"logsDirectory\": \"Logs\",\n  \"filePrefix\": \"SheetKraft\",\n  \"fileNamePattern\": \"^SheetKraft[.]log$\"\n}");

        LogvuConfigException error = Assert.Throws<LogvuConfigException>(() => LogvuConfigFile.Read(path));

        Assert.StartsWith($"Malformed JSON in '{Path.GetFullPath(path)}' at line 2, position ", error.Message, StringComparison.Ordinal);
        Assert.Contains("(path: $.$schema)", error.Message, StringComparison.Ordinal);
    }

    // ---- The examples of the user guide (docs/logvu.md) ---------------------------------------------------------------------------

    [Fact]
    public void The_configuration_example_of_the_guide_is_valid_and_reads()
    {
        const string example = """
            {
              "logsDirectory": "../Logs",
              "filePrefix": "SheetKraft",
              "fileNamePattern": "^SheetKraft(?:[0-9]+)?[.]log$",
              "activeFile": "SheetKraft.log",
              "format": "log4net-core"
            }
            """;

        Assert.True(SchemaAccepts(example).IsValid);
        Assert.True(LoaderAccepts(example));
    }

    [Fact]
    public void The_environment_script_example_of_the_guide_is_valid_and_reads()
    {
        const string example = """
            {
              "envScript": {
                "program": "pwsh",
                "args": ["-NoProfile", "-File", "${configDir}/scripts/artifacts-env.ps1"]
              },
              "logsDirectory": "${env:SK_ARTIFACTS}/bin/SheetKraftWebV3/debug/Logs",
              "filePrefix": "SheetKraft",
              "fileNamePattern": "^SheetKraft(?:[0-9]+)?[.]log$"
            }
            """;

        Assert.True(SchemaAccepts(example).IsValid);
        Assert.True(LoaderAccepts(example));
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------------------------

    private static JsonTypeInfo TypeInfo(Type type) =>
        LogvuConfigJsonContext.Default.GetTypeInfo(type) ?? throw new InvalidOperationException($"No generated metadata for {type.Name}.");

    private static JsonObject Definition(string name) =>
        SchemaRoot["definitions"]![name]!.AsObject();

    private static JsonObject Property(string name) =>
        SchemaRoot["properties"]![name]!.AsObject();

    // The object a node stands for: a $ref is followed to its definition (only #/definitions/<name> occurs in the schema).
    private static JsonObject Resolve(JsonObject node) =>
        node["$ref"] is JsonValue { } reference
            ? Definition(reference.GetValue<string>()["#/definitions/".Length..])
            : node;

    private static string Ref(JsonObject node) => node["$ref"]!.GetValue<string>();

    private static string[] Required(JsonObject node) =>
        node["required"] is JsonArray required ? required.Select(r => r!.GetValue<string>()).ToArray() : Array.Empty<string>();

    private static string[] EnumOf(JsonObject node) =>
        node["enum"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray();

    // The JSON types a node allows, looking into a $ref and into the branches of anyOf, oneOf and allOf.
    private static IReadOnlyList<string> TypesOf(JsonObject node)
    {
        var types = new List<string>();
        if (node["$ref"] is JsonValue)
        {
            types.AddRange(TypesOf(Resolve(node)));
        }

        if (node["type"] is JsonValue { } single)
        {
            types.Add(single.GetValue<string>());
        }
        else if (node["type"] is JsonArray many)
        {
            types.AddRange(many.Select(t => t!.GetValue<string>()));
        }

        foreach (string keyword in new[] { "anyOf", "oneOf", "allOf" })
        {
            if (node[keyword] is JsonArray branches)
            {
                foreach (JsonNode? branch in branches)
                {
                    types.AddRange(TypesOf(branch!.AsObject()));
                }
            }
        }

        return types;
    }

    // The JSON kind a C# property type is written as. A null value is allowed by the schema wherever the loader normalises one (see
    // the corpus), so only the kind is compared here.
    private static string KindOf(Type type)
    {
        Type underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string))
        {
            return "string";
        }

        if (underlying == typeof(int))
        {
            return "integer";
        }

        if (underlying == typeof(bool))
        {
            return "boolean";
        }

        if (underlying.IsGenericType && underlying.GetGenericTypeDefinition() == typeof(List<>))
        {
            return "array";
        }

        if (underlying.IsGenericType && underlying.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            return "object";
        }

        if (!underlying.IsValueType)
        {
            return "object";
        }

        throw new NotSupportedException($"No JSON schema kind for {type}.");
    }

    // Every generated property of the type is in the schema object with a compatible kind, and every schema property is a generated one.
    private static void AssertObjectMatches(Type type, JsonObject schemaObject)
    {
        JsonObject properties = schemaObject["properties"]!.AsObject();
        JsonTypeInfo info = TypeInfo(type);
        var modelNames = info.Properties.Select(p => p.Name).ToHashSet();

        foreach (string name in properties.Select(p => p.Key))
        {
            Assert.True(modelNames.Contains(name), $"{type.Name}: the schema has '{name}', which the model does not serialise.");
        }

        foreach (JsonPropertyInfo property in info.Properties)
        {
            Assert.True(properties.ContainsKey(property.Name), $"{type.Name}: the model serialises '{property.Name}', which the schema does not state.");

            JsonObject schemaProperty = properties[property.Name]!.AsObject();
            string kind = KindOf(property.PropertyType);
            Assert.True(
                TypesOf(schemaProperty).Contains(kind),
                $"{type.Name}.{property.Name}: the model is {kind}, the schema says {string.Join("/", TypesOf(schemaProperty))}.");
        }
    }

    // Every declared object with properties, with its path, depth first. The constraint subschemas (if, then, not) are not declared shapes.
    private static IEnumerable<(string Path, JsonObject Node)> ObjectsWithProperties(JsonNode? node, string path)
    {
        if (node is JsonObject obj)
        {
            if (obj["properties"] is JsonObject)
            {
                yield return (path, obj);
            }

            foreach (KeyValuePair<string, JsonNode?> child in obj)
            {
                if (child.Key is "if" or "then" or "not")
                {
                    continue;
                }

                foreach ((string childPath, JsonObject childNode) in ObjectsWithProperties(child.Value, $"{path}/{child.Key}"))
                {
                    yield return (childPath, childNode);
                }
            }
        }
        else if (node is JsonArray array)
        {
            for (int i = 0; i < array.Count; i++)
            {
                foreach ((string childPath, JsonObject childNode) in ObjectsWithProperties(array[i], $"{path}/{i}"))
                {
                    yield return (childPath, childNode);
                }
            }
        }
    }

    // The loader's minLevel table, which is private to the loader: read by reflection, so that the test follows the table itself.
    private static (string Name, LogLevel Level)[] LoaderMinLevelNames()
    {
        FieldInfo field = typeof(LogvuConfigLoader).GetField("MinLevelNames", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("The loader has no MinLevelNames table.");
        return ((ValueTuple<string, LogLevel>[])field.GetValue(null)!).Select(t => (t.Item1, t.Item2)).ToArray();
    }

    private static string LowerFirst(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    // Every name is matched in upper case, lower case and as written, and a pattern never matches a name it does not stand for.
    private static void AssertCaseInsensitiveMatch(string pattern, IEnumerable<string> names)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant);
        foreach (string name in names)
        {
            foreach (string spelling in new[] { name, name.ToUpperInvariant(), name.ToLowerInvariant() })
            {
                Assert.True(regex.IsMatch(spelling), $"The pattern does not match '{spelling}'.");
            }
        }
    }

    // True when the file reads (parses and validates, runs nothing).
    private static bool LoaderAccepts(string text) => LoaderError(text) is null;

    // The loader's message for a file that does not read, or null when it reads.
    private static string? LoaderError(string text)
    {
        using var dir = new ConfigTestDirectory();
        string path = dir.Write("logvu.json", text);
        try
        {
            _ = LogvuConfigFile.Read(path);
            return null;
        }
        catch (LogvuConfigException ex)
        {
            return ex.Message;
        }
    }

    // cfgedit's evaluator on the text, as cfgedit reads a JSON (with comments) document.
    private static EvaluationResult SchemaAccepts(string text)
    {
        ConfigDocument document = ConfigDocument.Parse(SourceText.Create(text, Encoding.UTF8, false), Formats.FromName("jsonc")!);
        Instance root = InstanceView.FromDocument(document)!;
        return JsonSchemaEvaluator.Evaluate(Schema, root);
    }
}
