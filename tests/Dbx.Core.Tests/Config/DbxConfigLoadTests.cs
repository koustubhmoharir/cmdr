using System.Text;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Shared.Core;
using static Dbx.Core.Tests.Config.ConfigFixtures;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// Loading a configuration file: the example of the design document, the empty and missing files, the encodings and byte-order marks,
/// malformed JSON, names with awkward characters, comments and trailing commas, and the typed parameter defaults.
/// </summary>
public class DbxConfigLoadTests
{
    /// <summary>The example of docs/dbx-design.md, verbatim.</summary>
    private const string DesignExample = """
        {
          "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json",
          "secrets": { "aws": { "region": "ap-south-1" } },
          "connections": {
            "sk-dev": {
              "provider": "Npgsql",
              "connectionString": "Host=postgres;Database=sk;Username=${aws-secret:dev/db#username};Password=${aws-secret:dev/db#password}",
              "variables": { "schema": "sk" },
              "queries": {
                "Users by type": {
                  "sql": "select * from {{.schema}}.{{users}} where {{type}} = {{@rowType}} and {{name}} like %{{@q}}%",
                  "parameters": { "rowType": { "type": "text", "default": "admin" } }
                }
              }
            }
          }
        }
        """;

    [Fact]
    public void The_design_example_loads_with_every_member_read()
    {
        DbxConfig config = Parse(DesignExample);

        Assert.Equal("ap-south-1", config.AwsRegion);
        Assert.Empty(config.Warnings);
        ConnectionSpec connection = Assert.Single(config.Connections);
        Assert.Equal("sk-dev", connection.Name);
        Assert.Equal("Npgsql", connection.Provider);
        Assert.Same(KnownProviders.PostgreSql, connection.ProviderInfo);
        Assert.Equal("Host=postgres;Database=sk;Username=${aws-secret:dev/db#username};Password=${aws-secret:dev/db#password}", connection.ConnectionString);
        Assert.Equal(new[] { new KeyValuePair<string, string>("schema", "sk") }, connection.Variables);
        Assert.Equal("sk", connection.VariableMap["schema"]);

        QuerySpec query = Assert.Single(connection.Queries);
        Assert.Equal("Users by type", query.Name);
        Assert.Equal("select * from {{.schema}}.{{users}} where {{type}} = {{@rowType}} and {{name}} like %{{@q}}%", query.Sql);
        ParameterSpec rowType = Assert.Single(query.Parameters);
        Assert.Equal(new ParameterSpec("rowType", ParameterType.Text, true, "admin", false), rowType);
    }

    [Fact]
    public void The_schema_uri_is_the_schema_file_id()
    {
        Assert.Equal("https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json", DbxConfig.SchemaUri);
    }

    [Fact]
    public void An_empty_object_is_a_valid_configuration_with_no_connections()
    {
        DbxConfig config = Parse("{}");

        Assert.Empty(config.Connections);
        Assert.Null(config.AwsRegion);
        Assert.Empty(config.Warnings);
        Assert.Equal(FullFilePath, config.Path);
        Assert.Null(config.Find("anything"));
    }

    [Fact]
    public void Find_is_ordinal_and_case_sensitive()
    {
        DbxConfig config = Parse(WithGoodConnection(string.Empty).Replace("\"c\"", "\"Sk\""));

        Assert.NotNull(config.Find("Sk"));
        Assert.Null(config.Find("sk"));
    }

    [Fact]
    public void A_missing_file_is_an_empty_configuration_with_its_full_path()
    {
        using var directory = new TempConfigDirectory();
        string path = directory.File("dbx.json");

        DbxConfig config = DbxConfigFile.Load(path);

        Assert.Equal(Path.GetFullPath(path), config.Path);
        Assert.Empty(config.Connections);
        Assert.Empty(config.Warnings);
    }

    [Fact]
    public void A_file_in_a_missing_folder_is_an_empty_configuration()
    {
        using var directory = new TempConfigDirectory();
        string path = Path.Combine(directory.Path, "no", "such", "dbx.json");

        DbxConfig config = DbxConfigFile.Load(path);

        Assert.Equal(Path.GetFullPath(path), config.Path);
        Assert.Empty(config.Connections);
    }

    [Fact]
    public void A_folder_given_as_the_file_is_a_configuration_error_naming_the_path()
    {
        using var directory = new TempConfigDirectory();

        DbxConfigException exception = Assert.Throws<DbxConfigException>(() => DbxConfigFile.Load(directory.Path));

        Assert.Equal($"Configuration file '{Path.GetFullPath(directory.Path)}': could not read the file: it is a folder", exception.Message);
        Assert.Null(exception.Pointer);
        Assert.Single(exception.Problems);
    }

    [Fact]
    public void An_invalid_path_is_a_configuration_error_with_no_location()
    {
        DbxConfigException exception = Assert.Throws<DbxConfigException>(() => DbxConfigFile.Load("bad\0path/dbx.json"));

        Assert.StartsWith("Invalid configuration path 'bad\0path/dbx.json': ", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.Pointer);
        ConfigCheckProblem problem = Assert.Single(exception.Problems);
        Assert.Equal(exception.Message, problem.Message);
    }

    [Fact]
    public void An_empty_file_is_malformed_JSON_at_line_1_column_1()
    {
        using var directory = new TempConfigDirectory();
        string path = directory.Write("dbx.json", Array.Empty<byte>());

        DbxConfigException exception = Assert.Throws<DbxConfigException>(() => DbxConfigFile.Load(path));

        Assert.StartsWith("malformed JSON at line 1, column 1: ", exception.Detail, StringComparison.Ordinal);
        Assert.Null(exception.Pointer);
    }

    [Fact]
    public void A_file_on_disk_loads_and_its_errors_name_the_full_path()
    {
        using var directory = new TempConfigDirectory();
        string path = directory.Write("dbx.json", DesignExample);

        DbxConfig config = DbxConfigFile.Load(path);
        Assert.Equal(Path.GetFullPath(path), config.Path);
        Assert.Single(config.Connections);

        string bad = directory.Write("bad.json", """{"x": 1}""");
        DbxConfigException exception = Assert.Throws<DbxConfigException>(() => DbxConfigFile.Load(bad));
        Assert.Equal($"Configuration file '{Path.GetFullPath(bad)}': x: unknown member", exception.Message);
    }

    [Fact]
    public void A_UTF_8_byte_order_mark_is_skipped()
    {
        using var directory = new TempConfigDirectory();
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(DesignExample)];

        DbxConfig config = DbxConfigFile.Load(directory.Write("dbx.json", bytes));

        Assert.Single(config.Connections);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, (byte)'{', 0x00, (byte)'}', 0x00 })]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, (byte)'{', 0x00, (byte)'}' })]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, (byte)'{', 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, (byte)'{' })]
    public void A_UTF_16_or_UTF_32_byte_order_mark_is_refused_with_its_message(byte[] bytes)
    {
        using var directory = new TempConfigDirectory();
        string path = directory.Write("dbx.json", bytes);

        DbxConfigException exception = Assert.Throws<DbxConfigException>(() => DbxConfigFile.Load(path));

        Assert.Equal($"Configuration file '{Path.GetFullPath(path)}': must be UTF-8 encoded", exception.Message);
        Assert.Equal("must be UTF-8 encoded", exception.Detail);
        Assert.Null(exception.Pointer);
    }

    [Theory]
    [InlineData(new byte[] { (byte)'{', 0xC3, (byte)'}' })]
    [InlineData(new byte[] { (byte)'{', 0xED, 0xA0, 0x80, (byte)'}' })]
    [InlineData(new byte[] { (byte)'{', 0xFF, (byte)'}' })]
    public void Invalid_UTF_8_is_refused_with_its_message(byte[] bytes)
    {
        using var directory = new TempConfigDirectory();
        string path = directory.Write("dbx.json", bytes);

        DbxConfigException exception = Assert.Throws<DbxConfigException>(() => DbxConfigFile.Load(path));

        Assert.Equal($"Configuration file '{Path.GetFullPath(path)}': must be UTF-8 encoded", exception.Message);
    }

    [Fact]
    public void A_text_with_an_unpaired_surrogate_cannot_be_UTF_8_and_is_refused()
    {
        DbxConfigException exception = Fail("{\"x\": \"\uD800\"}");

        Assert.Equal(MessageFor("must be UTF-8 encoded"), exception.Message);
        Assert.Null(exception.Pointer);
    }

    [Fact]
    public void Malformed_JSON_reports_line_and_column_with_no_pointer()
    {
        const string text = "{\n  \"connections\": {\n    \"c\" 1\n";

        DbxConfigException exception = Fail(text);

        Assert.StartsWith($"Configuration file '{FullFilePath}': malformed JSON at line 3, column 9: ", exception.Message, StringComparison.Ordinal);
        Assert.StartsWith("malformed JSON at line 3, column 9: ", exception.Detail, StringComparison.Ordinal);
        Assert.Null(exception.Pointer);
        ConfigCheckProblem problem = Assert.Single(exception.Problems);
        Assert.Null(problem.Pointer);
        Assert.DoesNotContain("LineNumber", exception.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_JSON_column_counts_UTF_16_units_not_bytes()
    {
        // The unknown character is after "é" (two bytes) and "😀" (four bytes, two UTF-16 units): column 11 in UTF-16.
        const string text = "{\"é😀\": 1 x}";

        DbxConfigException exception = Fail(text);

        Assert.StartsWith("malformed JSON at line 1, column 11: ", exception.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_allowed()
    {
        const string text = """
            {
              // the schema, as editors read it
              "connections": {
                "c": {
                  "provider": "Npgsql", /* the provider */
                  "connectionString": "Host=postgres",
                  "queries": { "q": { "sql": "select 1", }, },
                },
              },
            }
            """;

        DbxConfig config = Parse(text);

        Assert.Equal("select 1", config.Find("c")!.Queries.Single().Sql);
    }

    [Fact]
    public void Provider_names_ignore_case_and_are_kept_as_written()
    {
        DbxConfig config = Parse(OneConnection("\"provider\": \"npgsql\", \"connectionString\": \"Host=a\""));

        ConnectionSpec connection = config.Find("c")!;
        Assert.Equal("npgsql", connection.Provider);
        Assert.Same(KnownProviders.PostgreSql, connection.ProviderInfo);
    }

    [Fact]
    public void A_connection_string_is_kept_exactly_as_written()
    {
        const string connectionString = "Server=db;Password=\"a;b'c\"";

        ConnectionSpec connection = Parse(OneConnection($"\"provider\": \"Microsoft.Data.SqlClient\", \"connectionString\": {System.Text.Json.JsonSerializer.Serialize(connectionString)}")).Find("c")!;

        Assert.Equal(connectionString, connection.ConnectionString);
        Assert.Same(KnownProviders.SqlServer, connection.ProviderInfo);
    }

    [Fact]
    public void Quotes_and_surrogate_pairs_in_names_and_values_are_kept_exactly()
    {
        const string name = "say \"hi\" 'x' \U0001F600 \U0001F468\u200D\U0001F469\u200D\U0001F467";
        string text = OneConnection(GoodConnection + ", \"variables\": { \"v\\u0027\": \"\\u0000x\\ud83d\\ude00\" }, \"queries\": { \"q\\\"1\": { \"sql\": \"select 'it''s' \" } }")
            .Replace("\"c\"", System.Text.Json.JsonSerializer.Serialize(name));

        DbxConfig config = Parse(text);

        ConnectionSpec connection = config.Find(name)!;
        Assert.Equal(name, connection.Name);
        Assert.Equal("\0x\U0001F600", connection.VariableMap["v'"]);
        Assert.Equal("select 'it''s' ", connection.Queries.Single().Sql);
        Assert.Equal("q\"1", connection.Queries.Single().Name);
    }

    [Fact]
    public void A_NUL_in_a_template_is_kept_in_the_sql_text()
    {
        ConnectionSpec connection = Parse(WithGoodConnection("\"queries\": { \"q\": { \"sql\": \"select '\\u0000' -- \\u0001\" } }")).Find("c")!;

        Assert.Equal("select '\0' -- \u0001", connection.Queries.Single().Sql);
    }

    [Fact]
    public void A_very_long_sql_is_loaded_whole()
    {
        string body = string.Concat(Enumerable.Repeat("select 1 /* 0123456789 */ + ", 20000)) + "0";
        string text = WithGoodConnection("\"queries\": { \"q\": { \"sql\": " + System.Text.Json.JsonSerializer.Serialize(body) + " } }");

        QuerySpec query = Parse(text).Find("c")!.Queries.Single();

        Assert.Equal(body, query.Sql);
        Assert.Equal(body.Length, query.Sql.Length);
    }

    [Fact]
    public void Names_with_accented_letters_and_line_separators_are_valid()
    {
        DbxConfig config = Parse(WithGoodConnection("\"queries\": { \"Users \\u00e9 \\u2028\": { \"sql\": \"select 1\" } }"));

        Assert.Equal("Users \u00e9 \u2028", config.Find("c")!.Queries.Single().Name);
    }

    [Fact]
    public void Typed_defaults_are_converted_to_their_CLR_types()
    {
        const string text = """
            {
              "connections": {
                "c": {
                  "provider": "Npgsql",
                  "connectionString": "Host=a",
                  "queries": {
                    "q": {
                      "sql": "select 1",
                      "parameters": {
                        "untyped": { "default": "x" },
                        "text": { "type": "text", "default": "" },
                        "count": { "type": "int", "default": 9223372036854775807 },
                        "low": { "type": "int", "default": -9223372036854775808 },
                        "amount": { "type": "decimal", "default": 1.10 },
                        "negative": { "type": "decimal", "default": -0.5e1 },
                        "flag": { "type": "bool", "default": true },
                        "day": { "type": "date", "default": "2028-02-29" },
                        "moment": { "type": "datetime", "default": "2026-12-05T10:20:30" },
                        "fraction": { "type": "datetime", "default": "2026-12-05T10:20:30.1234567" },
                        "nothing": { "nullable": true, "default": null },
                        "blank": { "type": "text", "nullable": true },
                        "none": { "type": "int" }
                      }
                    }
                  }
                }
              }
            }
            """;

        IReadOnlyList<ParameterSpec> parameters = Parse(text).Find("c")!.Queries.Single().Parameters;

        Assert.Equal(new ParameterSpec("untyped", ParameterType.Text, true, "x", false), parameters[0]);
        Assert.Equal(new ParameterSpec("text", ParameterType.Text, true, string.Empty, false), parameters[1]);
        Assert.Equal(new ParameterSpec("count", ParameterType.Int, true, long.MaxValue, false), parameters[2]);
        Assert.Equal(new ParameterSpec("low", ParameterType.Int, true, long.MinValue, false), parameters[3]);
        Assert.Equal(new ParameterSpec("amount", ParameterType.Decimal, true, 1.10m, false), parameters[4]);
        Assert.Equal(new ParameterSpec("negative", ParameterType.Decimal, true, -5m, false), parameters[5]);
        Assert.Equal(new ParameterSpec("flag", ParameterType.Bool, true, true, false), parameters[6]);
        Assert.Equal(new ParameterSpec("day", ParameterType.Date, true, new DateOnly(2028, 2, 29), false), parameters[7]);
        Assert.Equal(new ParameterSpec("moment", ParameterType.DateTime, true, new DateTime(2026, 12, 5, 10, 20, 30), false), parameters[8]);
        var fractional = (DateTime)parameters[9].Default!;
        Assert.Equal(new DateTime(2026, 12, 5, 10, 20, 30).AddTicks(1234567), fractional);
        Assert.Equal(DateTimeKind.Unspecified, fractional.Kind);
        Assert.Equal(new ParameterSpec("nothing", ParameterType.Text, true, null, true), parameters[10]);
        Assert.Equal(new ParameterSpec("blank", ParameterType.Text, false, null, true), parameters[11]);
        Assert.Equal(new ParameterSpec("none", ParameterType.Int, false, null, false), parameters[12]);
    }

    [Fact]
    public void A_parameter_is_read_in_file_order()
    {
        IReadOnlyList<ParameterSpec> parameters = Parse(WithGoodConnection(
            "\"queries\": { \"q\": { \"sql\": \"select @b @a\", \"parameters\": { \"b\": {}, \"a\": {} } } }"))
            .Find("c")!.Queries.Single().Parameters;

        Assert.Equal(new[] { "b", "a" }, parameters.Select(parameter => parameter.Name));
    }

    [Fact]
    public void The_variables_are_kept_in_file_order_and_looked_up_by_name()
    {
        ConnectionSpec connection = Parse(WithGoodConnection("\"variables\": { \"zeta\": \"1\", \"alpha\": \"2\", \"Alpha\": \"3\" }")).Find("c")!;

        Assert.Equal(
            new[] { "zeta", "alpha", "Alpha" },
            connection.Variables.Select(pair => pair.Key));
        Assert.Equal("2", connection.VariableMap["alpha"]);
        Assert.Equal("3", connection.VariableMap["Alpha"]);
        Assert.False(connection.VariableMap.ContainsKey("ALPHA"));
    }

    [Fact]
    public void The_region_of_secrets_is_read_wherever_the_secrets_member_stands()
    {
        string text = "{ \"connections\": { \"c\": { " + GoodConnection + " } }, \"secrets\": { \"aws\": { \"region\": \"eu-west-1\" } } }";

        Assert.Equal("eu-west-1", Parse(text).AwsRegion);
    }

    [Fact]
    public void A_blank_region_is_no_region()
    {
        DbxConfig config = Parse("{ \"secrets\": { \"aws\": { \"region\": \"   \" } } }");

        Assert.Null(config.AwsRegion);
    }

    [Fact]
    public void Load_and_Parse_agree_on_the_same_text()
    {
        using var directory = new TempConfigDirectory();
        string path = directory.Write("dbx.json", DesignExample);

        DbxConfig fromFile = DbxConfigFile.Load(path);
        DbxConfig fromText = DbxConfigFile.Parse(path, DesignExample);

        Assert.Equal(fromFile.Connections.Single().Name, fromText.Connections.Single().Name);
        Assert.Equal(fromFile.Connections.Single().ConnectionString, fromText.Connections.Single().ConnectionString);
    }

    [Fact]
    public void DefaultPath_is_dbx_json_in_the_application_data_folder()
    {
        string? path = DbxConfigFile.DefaultPath();

        Assert.NotNull(path);
        Assert.Equal("dbx.json", Path.GetFileName(path));
        Assert.Equal("dbx", Path.GetFileName(Path.GetDirectoryName(path)));
        Assert.Equal(path, Path.GetFullPath(path));
    }
}
