using System.Text;
using System.Text.Json;
using Cfgedit;
using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Core;

namespace Cfgedit.Tests;

/// <summary>
/// The command line. The host's actions are replaced by stubs, so no terminal is started: the picker and the window are recorded, and
/// the recent list is a temporary store.
/// </summary>
public sealed class ProgramTests : IDisposable
{
    private readonly string _store = Path.Combine(Path.GetTempPath(), $"cfgedit-store-{Guid.NewGuid():N}.json");
    private readonly string _settings = Path.Combine(Path.GetTempPath(), $"cfgedit-settings-{Guid.NewGuid():N}.json");
    private readonly string _cache = Path.Combine(Path.GetTempPath(), $"cfgedit-schema-cache-{Guid.NewGuid():N}");
    private readonly List<string> _files = [];

    [Fact]
    public void Version_prints_the_informational_version()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(["--version"], stdout, stderr);

        Assert.Equal(0, code);
        Assert.StartsWith("cfgedit ", stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void No_arguments_show_the_picker_with_the_recent_list_and_print_nothing()
    {
        int pickers = 0;
        RecentFiles? shown = null;
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run([], stdout, stderr, recent => { pickers++; shown = recent; }, (_, _, _) => throw new InvalidOperationException(), () => RecentFiles.Load(_store));

        Assert.Equal(0, code);
        Assert.Equal(1, pickers);
        Assert.NotNull(shown);
        Assert.Equal(_store, shown!.StorePath);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void Unknown_option_prints_usage_to_stderr_and_returns_2()
    {
        Outcome outcome = Run("--bogus");

        Assert.Equal(2, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.StartsWith("usage: cfgedit <file>", outcome.Stderr);
        Assert.Equal(0, outcome.Pickers);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void Empty_string_argument_prints_usage_to_stderr_and_returns_2()
    {
        Outcome outcome = Run("");

        Assert.Equal(2, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.StartsWith("usage: cfgedit <file>", outcome.Stderr);
    }

    [Fact]
    public void The_file_and_the_format_option_are_accepted_in_either_order()
    {
        string path = TempFile("settings.txt", "{\"a\": 1}");

        Outcome before = Run("--format", "json5", path);
        Outcome after = Run(path, "--format", "json5");

        Assert.Equal(0, before.Code);
        Assert.Equal(0, after.Code);
        Assert.Equal("json5", Assert.Single(before.Ran).File.Format.Name);
        Assert.Equal("json5", Assert.Single(after.Ran).File.Format.Name);
        Assert.Equal(path, Assert.Single(after.Ran).Path);
    }

    [Fact]
    public void A_valid_format_option_overrides_the_extension()
    {
        string path = TempFile("data.json", "<root/>");

        Outcome outcome = Run(path, "--format", "XML");

        Assert.Equal(0, outcome.Code);
        Assert.Equal("xml", Assert.Single(outcome.Ran).File.Format.Name);
    }

    [Fact]
    public void An_unknown_format_option_is_a_usage_error_and_opens_nothing()
    {
        string path = TempFile("data.json", "{}");

        Outcome outcome = Run(path, "--format", "ini");

        Assert.Equal(2, outcome.Code);
        Assert.Equal("cfgedit: unknown format 'ini'; use xml, json, jsonc, json5, env, toml or yaml" + Environment.NewLine, outcome.Stderr);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void The_env_format_option_opens_a_file_as_env_whatever_its_name()
    {
        string path = TempFile("settings.txt", "A=1\n");

        Outcome outcome = Run(path, "--format", "env");

        Assert.Equal(0, outcome.Code);
        Assert.Equal("env", Assert.Single(outcome.Ran).File.Format.Name);
    }

    [Fact]
    public void The_toml_format_option_opens_a_file_as_toml_whatever_its_name()
    {
        string path = TempFile("settings.txt", "a = 1\n");

        Outcome outcome = Run(path, "--format", "toml");

        Assert.Equal(0, outcome.Code);
        Assert.Equal("toml", Assert.Single(outcome.Ran).File.Format.Name);
    }

    [Fact]
    public void The_yaml_format_option_opens_a_file_as_yaml_whatever_its_name()
    {
        string path = TempFile("settings.txt", "a: 1\n");

        Outcome outcome = Run(path, "--format", "yaml");

        Assert.Equal(0, outcome.Code);
        Assert.Equal("yaml", Assert.Single(outcome.Ran).File.Format.Name);
    }

    [Fact]
    public void The_usage_line_lists_env_toml_and_yaml_as_formats()
    {
        Outcome outcome = Run("--bogus");

        Assert.Equal(2, outcome.Code);
        Assert.StartsWith("usage: cfgedit <file> [--format xml|json|jsonc|json5|env|toml|yaml]" + Environment.NewLine, outcome.Stderr);
    }

    [Fact]
    public void A_format_option_without_a_value_is_a_usage_error()
    {
        string path = TempFile("data.json", "{}");

        Outcome outcome = Run(path, "--format");

        Assert.Equal(2, outcome.Code);
        Assert.StartsWith("usage: cfgedit <file>", outcome.Stderr);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void Two_files_are_a_usage_error()
    {
        string first = TempFile("a.json", "{}");
        string second = TempFile("b.json", "{}");

        Outcome outcome = Run(first, second);

        Assert.Equal(2, outcome.Code);
        Assert.StartsWith("usage: cfgedit <file>", outcome.Stderr);
        Assert.Empty(outcome.Ran);
    }

    [Theory]
    [InlineData("<settings><add/></settings>", "xml")]
    [InlineData("  \n\t<settings/>", "xml")]
    [InlineData("{\"a\": 1}", "json5")]
    [InlineData("  [1, 2]", "json5")]
    public void A_file_with_an_unknown_extension_is_sniffed_by_its_first_character(string content, string expected)
    {
        string path = TempFile("settings.dat", content);

        Outcome outcome = Run(path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(expected, Assert.Single(outcome.Ran).File.Format.Name);
    }

    [Fact]
    public void A_file_whose_format_cannot_be_told_is_reported_and_not_opened()
    {
        string path = TempFile("notes.dat", "hello");

        Outcome outcome = Run(path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal($"cfgedit: cannot tell the format of {path}; use --format" + Environment.NewLine, outcome.Stderr);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void A_missing_file_starts_the_new_file_flow_with_the_format_named_and_returns_0()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.json");

        Outcome outcome = Run(path, "--format", "json5");

        Assert.Equal(0, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stderr);
        Assert.Equal(new[] { $"{path}|json5" }, outcome.Created);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void A_missing_file_without_a_format_option_passes_no_format_to_the_new_file_flow()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.json");

        Outcome outcome = Run(path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(new[] { $"{path}|" }, outcome.Created);
    }

    [Fact]
    public void A_new_file_flow_that_fails_is_reported_on_stderr_and_returns_1()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.json");

        Outcome outcome = RunWith(new CfgeditException("the new file cannot be made") { Path = path }, path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal($"cfgedit: {path}: the new file cannot be made" + Environment.NewLine, outcome.Stderr);
    }

    [Fact]
    public void A_file_that_is_a_directory_is_reported_on_stderr_and_returns_1()
    {
        string path = Path.GetTempPath();

        Outcome outcome = Run(path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal($"cfgedit: {path}: is a directory" + Environment.NewLine, outcome.Stderr);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void A_file_that_does_not_parse_opens_the_window_in_text_mode_and_returns_0()
    {
        string path = TempFile("broken.json", "{\n  \"a\": ,\n}");

        Outcome outcome = Run(path, "--format", "json");

        Assert.Equal(0, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stderr);
        OpenedFile opened = Assert.Single(outcome.Ran);
        Assert.Null(opened.Document);
        Assert.Equal($"{path}:2:8: expected a value but found ','", CfgeditHost.Describe(opened.File.ParseError!));
    }

    [Fact]
    public void Check_of_a_file_that_parses_prints_nothing_and_returns_0_without_the_window()
    {
        string path = TempFile("good.json", "{\"a\": 1}");

        Outcome outcome = Run("--check", path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.Equal(string.Empty, outcome.Stderr);
        Assert.Empty(outcome.Ran);
        Assert.Equal(0, outcome.Pickers);
    }

    [Fact]
    public void Check_of_a_parse_error_prints_path_line_and_column_and_returns_1()
    {
        string path = TempFile("broken.json", "{\n  \"a\": ,\n}");

        Outcome outcome = Run(path, "--check", "--format", "json");

        Assert.Equal(1, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.Equal($"{path}:2:8: expected a value but found ','" + Environment.NewLine, outcome.Stderr);
        Assert.Empty(outcome.Ran);
        Assert.Empty(outcome.Created);
    }

    [Fact]
    public void Check_of_a_missing_file_prints_the_path_and_returns_1_without_the_new_file_flow()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.json");

        Outcome outcome = Run("--check", path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal($"{path}: the file does not exist" + Environment.NewLine, outcome.Stderr);
        Assert.Empty(outcome.Created);
    }

    [Fact]
    public void Check_with_an_unknown_format_is_a_usage_error_returning_2()
    {
        string path = TempFile("good.json", "{}");

        Outcome outcome = Run("--check", path, "--format", "ini");

        Assert.Equal(2, outcome.Code);
        Assert.Equal("cfgedit: unknown format 'ini'; use xml, json, jsonc, json5, env, toml or yaml" + Environment.NewLine, outcome.Stderr);
    }

    [Fact]
    public void Check_without_a_file_or_with_two_checks_is_a_usage_error_returning_2()
    {
        string path = TempFile("good.json", "{}");

        Assert.Equal(2, Run("--check").Code);
        Assert.Equal(2, Run("--check", "--check", path).Code);
    }

    [Fact]
    public void A_file_that_opens_is_recorded_at_the_front_of_the_recent_list()
    {
        string first = TempFile("first.json", "{}");
        string second = TempFile("second.json", "{}");

        Run(first);
        Run(second);
        Run(first);

        Assert.Equal(new[] { Path.GetFullPath(first), Path.GetFullPath(second) }, RecentFiles.Load(_store).Files);
    }

    [Fact]
    public void A_file_that_does_not_open_is_not_recorded()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.json");

        Run(path);

        Assert.Empty(RecentFiles.Load(_store).Files);
    }

    [Fact]
    public void The_usage_lists_the_check_and_the_schema_options_after_the_format_line()
    {
        Outcome outcome = Run("--bogus");

        Assert.Equal(
            "usage: cfgedit <file> [--format xml|json|jsonc|json5|env|toml|yaml]" + Environment.NewLine
            + "       cfgedit <file> [--schema <path|uri> | --no-schema]" + Environment.NewLine
            + "       cfgedit <file> --check [--format xml|json|jsonc|json5|env|toml|yaml] [--schema <path|uri> | --no-schema]" + Environment.NewLine
            + "       cfgedit               pick a recently used file" + Environment.NewLine
            + "       cfgedit --version" + Environment.NewLine,
            outcome.Stderr);
    }

    [Theory]
    [InlineData("--schema")]
    [InlineData("--schema", "")]
    [InlineData("--schema", "a.json", "--no-schema")]
    [InlineData("--no-schema", "--schema", "a.json")]
    [InlineData("--schema", "a.json", "--schema", "b.json")]
    [InlineData("--no-schema", "--no-schema")]
    public void A_schema_option_without_a_value_repeated_or_combined_is_a_usage_error(params string[] options)
    {
        string path = TempFile("data.json", "{}");

        Outcome outcome = Run([path, .. options]);

        Assert.Equal(2, outcome.Code);
        Assert.StartsWith("usage: cfgedit <file>", outcome.Stderr, StringComparison.Ordinal);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void The_schema_options_are_accepted_before_or_after_the_file_and_the_check_flag()
    {
        string path = TempFile("data.json", "{}");
        string schema = TempFile("any.schema.json", "{}");

        Outcome before = Run("--schema", schema, "--check", path);
        Outcome after = Run(path, "--no-schema", "--check");

        Assert.Equal(0, before.Code);
        Assert.Equal(string.Empty, before.Stderr);
        Assert.Equal(0, after.Code);
        Assert.Equal(string.Empty, after.Stderr);
    }

    [Fact]
    public void Check_prints_each_schema_error_at_its_position_in_document_order_and_returns_1()
    {
        string schema = TempFile("app.schema.json", AppSchema);
        string path = TempFile("app.json", "{\n  \"$schema\": \"" + Path.GetFileName(schema) + "\",\n  \"port\": 70000,\n  \"name\": 5\n}");

        Outcome outcome = Run("--check", path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.Equal(
            $"{path}:1:1: error: missing required property program" + Environment.NewLine
            + $"{path}:3:11: error: 70000 is above the maximum 65535" + Environment.NewLine
            + $"{path}:4:11: error: expected string, found number 5" + Environment.NewLine,
            outcome.Stderr);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void Check_of_an_XML_file_prints_each_schema_error_at_its_position_and_returns_1()
    {
        string schema = TempFile("config.xsd", """
            <?xml version="1.0"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="config">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="server">
                      <xs:complexType>
                        <xs:attribute name="port" use="required">
                          <xs:simpleType>
                            <xs:restriction base="xs:int">
                              <xs:maxInclusive value="65535"/>
                            </xs:restriction>
                          </xs:simpleType>
                        </xs:attribute>
                      </xs:complexType>
                    </xs:element>
                    <xs:element name="count" type="xs:int" minOccurs="0"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """);
        string path = TempFile(
            "config.xml",
            "<config xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"" + Path.GetFileName(schema) + "\">\n"
            + "  <server port=\"70000\"/>\n"
            + "  <count>abc</count>\n"
            + "</config>\n");

        Outcome outcome = Run("--check", path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stdout);
        Assert.Equal(
            $"{path}:2:17: error: The 'port' attribute is invalid - The value '70000' is invalid according to its datatype 'Int' - The MaxInclusive constraint failed" + Environment.NewLine
            + $"{path}:3:10: error: The 'count' element is invalid - The value 'abc' is invalid according to its datatype 'http://www.w3.org/2001/XMLSchema:int' - The string 'abc' is not a valid Int32 value" + Environment.NewLine,
            outcome.Stderr);
        Assert.Empty(outcome.Ran);
    }

    [Fact]
    public void Check_of_warnings_only_prints_them_and_returns_0()
    {
        string path = TempFile("dup.json", "{\n  \"a\": 1,\n  \"a\": 2\n}");

        Outcome outcome = Run("--check", "--schema", TempFile("any.schema.json", "{}"), path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(
            $"{path}:3:3: warning: duplicate key; most readers use the last one" + Environment.NewLine,
            outcome.Stderr);
    }

    [Fact]
    public void No_schema_checks_nothing_even_when_the_file_names_a_schema_that_is_missing()
    {
        string path = TempFile("app.json", "{\"$schema\": \"cfgedit-missing-schema.json\", \"port\": \"x\"}");

        Outcome outcome = Run("--check", "--no-schema", path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stderr);
    }

    [Fact]
    public void A_schema_that_does_not_exist_is_an_error_naming_it_and_returns_1()
    {
        string path = TempFile("app.json", "{}");
        string missing = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.schema.json");

        Outcome outcome = Run("--check", "--schema", missing, path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal($"{path}: error: schema {new Uri(missing).AbsoluteUri}: the file does not exist" + Environment.NewLine, outcome.Stderr);
    }

    [Fact]
    public void A_remote_schema_is_reported_as_not_checked_and_returns_0()
    {
        string path = TempFile("app.json", "{}");

        Outcome outcome = Run("--check", "--schema", "https://example.test/app.schema.json", path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(
            $"{path}: warning: schema https://example.test/app.schema.json not checked: not in the cache (open the file in cfgedit to fetch it)" + Environment.NewLine,
            outcome.Stderr);
    }

    [Fact]
    public void A_remote_schema_in_the_cache_is_checked_without_a_fetch()
    {
        const string url = "https://example.test/cached.schema.json";
        string? written = new SchemaCache(_cache).Write(new Uri(url), Encoding.UTF8.GetBytes("{\"required\": [\"program\"]}"), null, null);
        Assert.Null(written);
        string path = TempFile("app.json", "{\"program\": \"a\"}");

        Outcome outcome = Run("--check", "--schema", url, path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stderr);
    }

    [Fact]
    public void A_remote_schema_in_the_cache_reports_what_the_document_gets_wrong()
    {
        const string url = "https://example.test/cached.schema.json";
        Assert.Null(new SchemaCache(_cache).Write(new Uri(url), Encoding.UTF8.GetBytes("{\"required\": [\"program\"]}"), null, null));
        string path = TempFile("app.json", "{}");

        Outcome outcome = Run("--check", "--schema", url, path);

        Assert.Equal(1, outcome.Code);
        Assert.Equal($"{path}:1:1: error: missing required property program" + Environment.NewLine, outcome.Stderr);
    }

    [Fact]
    public void A_command_line_schema_beats_the_settings_pick()
    {
        string picked = TempFile("picked.schema.json", "{\"required\": [\"program\"]}");
        string cli = TempFile("cli.schema.json", "{}");
        string path = TempFile("app.json", "{}");
        WriteSettings($"{{ \"schemas\": [ {{ \"file\": {Json(path)}, \"schema\": {Json(picked)} }} ] }}");

        Outcome outcome = Run("--check", "--schema", cli, path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal(string.Empty, outcome.Stderr);
    }

    [Fact]
    public void The_settings_pick_is_checked_and_a_none_pick_overrides_the_reference_in_the_file()
    {
        string schema = TempFile("pick.schema.json", "{\"required\": [\"program\"]}");
        string path = TempFile("picked.json", "{}");
        WriteSettings($"{{ \"schemas\": [ {{ \"file\": {Json(path)}, \"schema\": {Json(schema)} }} ] }}");

        Outcome picked = Run("--check", path);

        Assert.Equal(1, picked.Code);
        Assert.Equal($"{path}:1:1: error: missing required property program" + Environment.NewLine, picked.Stderr);

        string none = TempFile("none.json", "{\"$schema\": " + Json(Path.GetFileName(schema)) + "}");
        WriteSettings($"{{ \"schemas\": [ {{ \"file\": {Json(none)}, \"schema\": null }} ] }}");

        Outcome overridden = Run("--check", none);

        Assert.Equal(0, overridden.Code);
        Assert.Equal(string.Empty, overridden.Stderr);
    }

    [Fact]
    public void A_settings_problem_is_a_warning_on_check_and_the_file_is_still_checked_without_it()
    {
        string path = TempFile("app.json", "{\"port\": 1}");
        WriteSettings("{ \"schemas\": 1 }");

        Outcome outcome = Run("--check", "--schema", TempFile("any.schema.json", "{}"), path);

        Assert.Equal(0, outcome.Code);
        Assert.Equal($"{path}: warning: settings {_settings}:1:3: schemas must be an array" + Environment.NewLine, outcome.Stderr);
    }

    [Theory]
    [InlineData(new string[0], null, false)]
    [InlineData(new[] { "--schema", "a.schema.json" }, "a.schema.json", false)]
    [InlineData(new[] { "--no-schema" }, null, true)]
    public void The_schema_options_reach_the_window_of_the_opened_file(string[] options, string? schema, bool noSchema)
    {
        string path = TempFile("data.json", "{}");
        var seen = new List<SchemaOptions>();

        int code = Program.Run(
            [path, .. options],
            new StringWriter(),
            new StringWriter(),
            _ => { },
            (_, _, window) => seen.Add(window),
            () => RecentFiles.Load(_store));

        Assert.Equal(0, code);
        Assert.Equal([new SchemaOptions(schema, noSchema)], seen);
    }

    private void WriteSettings(string text) => File.WriteAllText(_settings, text);

    private static string Json(string value) => JsonSerializer.Serialize(value);

    // A schema with one required member and two typed ones, for the position tests.
    private const string AppSchema =
        "{\"type\":\"object\",\"required\":[\"program\"],\"properties\":{\"port\":{\"type\":\"integer\",\"maximum\":65535},\"name\":{\"type\":\"string\"}}}";

    // What the command line passed to the new-file flow, as "path|format name" (the format name is empty when none was given).
    private sealed record Outcome(int Code, string Stdout, string Stderr, List<OpenedFile> Ran, int Pickers, List<string> Created);

    // Runs the command line with the picker, the window and the new-file flow replaced: the window's files and the new-file calls are
    // collected, and the recent list is the temp store.
    private Outcome Run(params string[] args) => RunWith(null, args);

    // As Run, and when failNew is given, the new-file flow throws it.
    private Outcome RunWith(CfgeditException? failNew, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var ran = new List<OpenedFile>();
        var created = new List<string>();
        int pickers = 0;
        int code = Program.Run(
            args,
            stdout,
            stderr,
            _ => pickers++,
            (file, _, _) => ran.Add(file),
            () => RecentFiles.Load(_store),
            (path, format, _) =>
            {
                created.Add($"{path}|{format?.Name ?? string.Empty}");
                if (failNew is not null)
                {
                    throw failNew;
                }
            },
            loadSettings: () => CfgeditSettings.Load(_settings),
            loadCache: () => new SchemaCache(_cache));
        return new Outcome(code, stdout.ToString(), stderr.ToString(), ran, pickers, created);
    }

    private string TempFile(string name, string content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-{Guid.NewGuid():N}-{name}");
        File.WriteAllText(path, content);
        _files.Add(path);
        return path;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string path in _files.Append(_store).Append(_settings))
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }
    }
}
