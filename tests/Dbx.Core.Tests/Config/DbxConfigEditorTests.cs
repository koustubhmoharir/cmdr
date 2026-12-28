using System.Text;
using System.Text.Json.Nodes;
using Dbx.Core.Config;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// The editor's changes, each checked against the exact text the file must have afterwards. Layouts: a missing file, <c>{}</c>, comments and
/// odd indentation, CRLF, a UTF-8 byte-order mark, and members in an unusual order. Conflicts, refusals and no-op edits must leave the file's
/// bytes and modification time as they were.
/// </summary>
public sealed class DbxConfigEditorTests : IDisposable
{
    private const string Schema = "https://example.invalid/schema.json";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-editor-" + Guid.NewGuid().ToString("N"));

    /// <summary>A file with comments, odd indentation, a trailing comment and a connection with variables and a query with parameters.</summary>
    private const string Commented = """
        // Team configuration
        {
            "$schema": "https://example.invalid/schema.json",
          "connections": {
              // the production database
              "prod": {
                  "queries": {
                      "all": { "sql": "select 1" },
                      "by id": { "sql": "select {{@id}}", "parameters": { "id": { "type": "int", "default": 1 } } }
                  },
                  "provider": "Npgsql",
                  "connectionString": "Host=prod"
              },
            "dev": { "provider": "Npgsql", "connectionString": "Host=dev", "variables": { "schema": "sk" } }
          }
          // end of connections
        }
        // trailing comment

        """;

    /// <summary>The same connections with <c>queries</c> before <c>provider</c>, and <c>$schema</c> after <c>connections</c>.</summary>
    private const string UnusualOrder = """
        {
          "connections": {
            "prod": {
              "queries": { "all": { "sql": "select 1" } },
              "connectionString": "Host=prod",
              "provider": "Npgsql"
            }
          },
          "$schema": "https://example.invalid/schema.json"
        }

        """;

    /// <summary>The empty object.</summary>
    private const string Empty = "{}";

    public DbxConfigEditorTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // ----- Helpers -----

    private string FilePath => Path.Combine(_folder, "dbx.json");

    private DbxConfigEditor Editor => new(FilePath);

    private static byte[] Bytes(string text, bool bom = false)
    {
        byte[] body = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        return bom ? [0xEF, 0xBB, 0xBF, .. body] : body;
    }

    private void Write(string text, bool bom = false) => File.WriteAllBytes(FilePath, Bytes(text, bom));

    private byte[] OnDisk => File.ReadAllBytes(FilePath);

    private void AssertFile(string expected, bool bom = false)
    {
        byte[] actual = OnDisk;
        bool hasBom = actual.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF });
        Assert.Equal(bom, hasBom);
        Assert.Equal(expected, Encoding.UTF8.GetString(hasBom ? actual[3..] : actual));
        Assert.Equal(Bytes(expected, bom), actual);
    }

    /// <summary>The text with <paramref name="from"/> replaced by <paramref name="to"/>; the source must hold it exactly once.</summary>
    private static string Replaced(string source, string from, string to)
    {
        Assert.Equal(1, CountOf(source, from));
        return source.Replace(from, to, StringComparison.Ordinal);
    }

    private static int CountOf(string source, string part)
    {
        int count = 0;
        for (int index = source.IndexOf(part, StringComparison.Ordinal); index >= 0; index = source.IndexOf(part, index + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string Crlf(string text) => text.Replace("\n", "\r\n", StringComparison.Ordinal);

    /// <summary>Lines joined with LF, with a trailing LF.</summary>
    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + "\n"));

    /// <summary>The layouts that every change is tried on, with the bytes the file has on disk.</summary>
    public static TheoryData<string, string> Layouts()
    {
        return new TheoryData<string, string>
        {
            { "commented", Commented },
            { "crlf", Crlf(Commented) },
            { "bom", Commented },
            { "unusual order", UnusualOrder },
        };
    }

    /// <summary>Writes the layout to the file: a byte-order mark is added for the layout named <c>bom</c>.</summary>
    private void WriteLayout(string layout, string text) => Write(text, bom: layout == "bom");

    private static bool HasBom(string layout) => layout == "bom";

    // ----- Creating -----

    [Fact]
    public void CreateIfMissing_writes_the_new_file_text_in_a_missing_folder_and_the_file_loads_empty()
    {
        string path = Path.Combine(_folder, "missing", "dbx.json");

        bool created = new DbxConfigEditor(path).CreateIfMissing();

        Assert.True(created);
        Assert.Equal(
            Lines(
                "{",
                "  \"$schema\": \"" + DbxConfig.SchemaUri + "\",",
                "  \"connections\": {}",
                "}"),
            Encoding.UTF8.GetString(File.ReadAllBytes(path)));
        Assert.Empty(DbxConfigFile.Load(path).Connections);
    }

    [Fact]
    public void CreateIfMissing_on_an_existing_file_returns_false_and_keeps_its_bytes()
    {
        Write(Commented, bom: true);
        byte[] before = OnDisk;
        DateTime written = File.GetLastWriteTimeUtc(FilePath);

        bool created = Editor.CreateIfMissing();

        Assert.False(created);
        Assert.Equal(before, OnDisk);
        Assert.Equal(written, File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public void CreateIfMissing_where_the_path_is_a_folder_is_a_DbxException_and_nothing_is_written()
    {
        string path = Path.Combine(_folder, "folder.json");
        Directory.CreateDirectory(path);

        DbxException ex = Assert.Throws<DbxException>(() => new DbxConfigEditor(path).CreateIfMissing());

        Assert.Contains("it is a folder", ex.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
        Assert.Empty(Directory.GetFiles(path));
    }

    // ----- Adding -----

    [Fact]
    public void Add_to_a_missing_file_creates_the_folder_and_the_file()
    {
        string path = Path.Combine(_folder, "missing", "dbx.json");

        DbxConfig config = new DbxConfigEditor(path).AddConnection("sk", "Npgsql", "Host=db");

        Assert.Equal(
            Lines(
                "{",
                "  \"$schema\": \"" + DbxConfig.SchemaUri + "\",",
                "  \"connections\": {",
                "    \"sk\": {",
                "      \"provider\": \"Npgsql\",",
                "      \"connectionString\": \"Host=db\"",
                "    }",
                "  }",
                "}"),
            Encoding.UTF8.GetString(File.ReadAllBytes(path)));
        ConnectionSpecCheck(config, "sk", "Npgsql", "Host=db");
    }

    [Fact]
    public void Add_to_a_one_line_empty_object_keeps_cfgedit_inline_layout()
    {
        // cfgedit makes an empty container multi-line only when the document has a line break anywhere; a one-line file stays one line.
        Write(Empty);

        DbxConfig config = Editor.AddConnection("sk", "Npgsql", "Host=db");

        AssertFile("{\"connections\": {\"sk\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=db\"}}}");
        ConnectionSpecCheck(config, "sk", "Npgsql", "Host=db");
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Add_appends_the_connection_after_the_last_one_and_keeps_every_other_byte(string layout, string text)
    {
        WriteLayout(layout, text);

        DbxConfig config = Editor.AddConnection("new", "Microsoft.Data.SqlClient", "Server=srv");

        Assert.Equal(DbxConfigFile.Parse(FilePath, text).Connections.Count + 1, config.Connections.Count);
        string expected = layout switch
        {
            "crlf" => Crlf(CommentedAfterAdd),
            "unusual order" => UnusualOrderAfterAdd,
            _ => CommentedAfterAdd,
        };
        AssertFile(expected, bom: HasBom(layout));
    }

    /// <summary>The commented layout after the connection is added: the last member gets its comma, and the new member follows it.</summary>
    private static string CommentedAfterAdd => Replaced(
        Commented,
        "    \"dev\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=dev\", \"variables\": { \"schema\": \"sk\" } }\n",
        Lines(
            "    \"dev\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=dev\", \"variables\": { \"schema\": \"sk\" } },",
            "    \"new\": {",
            "        \"provider\": \"Microsoft.Data.SqlClient\",",
            "        \"connectionString\": \"Server=srv\"",
            "    }"));

    private static string UnusualOrderAfterAdd => Replaced(
        UnusualOrder,
        "    }\n  },\n",
        Lines(
            "    },",
            "    \"new\": {",
            "      \"provider\": \"Microsoft.Data.SqlClient\",",
            "      \"connectionString\": \"Server=srv\"",
            "    }",
            "  },"));

    [Fact]
    public void Add_refuses_an_existing_name_and_writes_nothing()
    {
        Write(Commented);
        DateTime before = SetOldTime();

        DbxException ex = Assert.Throws<DbxException>(() => Editor.AddConnection("dev", "Npgsql", "Host=x"));

        Assert.Equal("connection 'dev' already exists", ex.Message);
        AssertFile(Commented);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public void Add_refuses_an_unknown_provider_and_writes_nothing()
    {
        Write(Commented);
        DateTime before = SetOldTime();

        DbxConfigException ex = Assert.Throws<DbxConfigException>(() => Editor.AddConnection("new", "NoSuchProvider", "Host=x"));

        Assert.StartsWith("Configuration file '", ex.Message);
        Assert.DoesNotContain("Host=x", ex.Message);
        AssertFile(Commented);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public void A_file_with_an_error_is_refused_until_it_is_fixed_and_is_not_written()
    {
        string broken = Lines("{", "  \"connections\": {},", "  \"bogus\": 1", "}");
        Write(broken);
        DateTime before = SetOldTime();

        DbxConfigException ex = Assert.Throws<DbxConfigException>(() => Editor.AddConnection("new", "Npgsql", "Host=x"));

        Assert.Contains("fix it first (F4 edits the file)", ex.Message);
        Assert.NotEmpty(ex.Problems);
        AssertFile(broken);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    // ----- Names and text -----

    [Theory]
    [InlineData("")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("tab\there")]
    public void An_invalid_connection_name_is_refused_before_the_file_is_read(string name)
    {
        Write("not json at all");

        DbxException ex = Assert.Throws<DbxException>(() => Editor.AddConnection(name, "Npgsql", "Host=x"));

        Assert.IsNotType<DbxConfigException>(ex);
        Assert.Equal("not json at all", Encoding.UTF8.GetString(OnDisk));
    }

    [Fact]
    public void An_unpaired_surrogate_in_a_name_or_text_is_refused()
    {
        Write(Empty);

        Assert.Throws<DbxException>(() => Editor.AddConnection("bad\uD800", "Npgsql", "Host=x"));
        Assert.Throws<DbxException>(() => Editor.AddConnection("ok", "Npgsql", "Host=\uDC00"));
        AssertFile(Empty);
    }

    [Fact]
    public void Values_with_quotes_backslashes_controls_and_non_ascii_are_written_as_valid_json()
    {
        Write(Empty);
        const string name = "a\"b\\c\u00e9\U0001F600 \u2028 end";
        const string sql = "select 'it''s' as \"x\\y\", N'é中' -- \u0001\u0000\n\tend\U0001F600";
        var editor = Editor;

        editor.AddConnection(name, "Npgsql", "Host=db");
        DbxConfig config = editor.SaveQuery(name, "q \"1\"\\", sql, null);

        ConnectionSpec connection = Assert.Single(config.Connections);
        Assert.Equal(name, connection.Name);
        QuerySpec query = Assert.Single(connection.Queries);
        Assert.Equal("q \"1\"\\", query.Name);
        Assert.Equal(sql, query.Sql);
        DbxConfig reloaded = DbxConfigFile.Load(FilePath);
        Assert.Equal(sql, reloaded.Connections[0].Queries[0].Sql);
    }

    // ----- Updating a connection -----

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Update_changes_only_the_values_that_differ(string layout, string text)
    {
        WriteLayout(layout, text);
        string expected = Replaced(text, "\"connectionString\": \"Host=prod\"", "\"connectionString\": \"Host=prod2\"");

        DbxConfig config = Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "prod", "Npgsql", "Host=prod2");

        Assert.Equal("Host=prod2", Assert.Single(config.Connections, c => c.Name == "prod").ConnectionString);
        Assert.Equal(Bytes(expected, HasBom(layout)), OnDisk);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Update_rename_changes_the_key_and_keeps_queries_and_layout(string layout, string text)
    {
        WriteLayout(layout, text);
        string expected = Replaced(text, "\"prod\": {", "\"production\": {");

        DbxConfig config = Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "production", "Npgsql", "Host=prod");

        Assert.Contains(config.Connections, c => c.Name == "production");
        Assert.Equal(Bytes(expected, HasBom(layout)), OnDisk);
    }

    [Fact]
    public void Update_rename_and_provider_together_keeps_the_rest_of_the_text()
    {
        Write(Commented);
        string expected = Replaced(
            Replaced(Commented, "\"prod\": {", "\"production\": {"),
            "\"provider\": \"Npgsql\",\n          \"connectionString\": \"Host=prod\"",
            "\"provider\": \"Microsoft.Data.SqlClient\",\n          \"connectionString\": \"Server=prod\"");

        Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "production", "Microsoft.Data.SqlClient", "Server=prod");

        AssertFile(expected);
    }

    [Fact]
    public void Update_refuses_when_the_provider_changed_in_the_file()
    {
        Write(Commented.Replace("\"provider\": \"Npgsql\",\n          \"connectionString\": \"Host=prod\"", "\"provider\": \"Microsoft.Data.SqlClient\",\n          \"connectionString\": \"Host=prod\"", StringComparison.Ordinal));
        DateTime before = SetOldTime();
        byte[] bytes = OnDisk;

        DbxException ex = Assert.Throws<DbxException>(() => Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "prod", "Npgsql", "Host=x"));

        Assert.Equal("connection 'prod' was changed in the file since it was loaded; reload and try again", ex.Message);
        Assert.Equal(bytes, OnDisk);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public void Update_refuses_when_the_connection_string_changed_in_the_file_and_the_message_has_no_connection_string()
    {
        Write(Commented.Replace("Host=prod", "Host=other", StringComparison.Ordinal));

        DbxException ex = Assert.Throws<DbxException>(() => Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "prod", "Npgsql", "Host=x"));

        Assert.Equal("connection 'prod' was changed in the file since it was loaded; reload and try again", ex.Message);
        Assert.DoesNotContain("Host=", ex.Message);
    }

    [Fact]
    public void Update_of_a_missing_connection_names_it()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.UpdateConnection("gone", "Npgsql", "Host=x", "gone", "Npgsql", "Host=y"));

        Assert.Equal("connection 'gone' no longer exists in the file", ex.Message);
    }

    [Fact]
    public void Update_refuses_a_new_name_that_exists()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "dev", "Npgsql", "Host=prod"));

        Assert.Equal("connection 'dev' already exists", ex.Message);
        AssertFile(Commented);
    }

    [Fact]
    public void Update_with_no_change_writes_nothing()
    {
        Write(Commented);
        DateTime before = SetOldTime();

        DbxConfig config = Editor.UpdateConnection("prod", "Npgsql", "Host=prod", "prod", "Npgsql", "Host=prod");

        Assert.Single(config.Connections, c => c.Name == "prod");
        AssertFile(Commented);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    // ----- Removing a connection -----

    [Fact]
    public void Remove_deletes_the_connection_with_its_queries_and_keeps_the_rest()
    {
        Write(Commented);

        DbxConfig config = Editor.RemoveConnection("prod");

        Assert.Equal(new[] { "dev" }, config.Connections.Select(c => c.Name));
        // The connection's comment above it goes with it (a deleted node takes its attached comments).
        string block = Lines(
            "      // the production database",
            "      \"prod\": {",
            "          \"queries\": {",
            "              \"all\": { \"sql\": \"select 1\" },",
            "              \"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } }",
            "          },",
            "          \"provider\": \"Npgsql\",",
            "          \"connectionString\": \"Host=prod\"",
            "      },");
        AssertFile(Replaced(Commented, block, string.Empty));
    }

    [Fact]
    public void A_change_to_a_connection_in_a_missing_file_names_it_and_creates_nothing()
    {
        DbxException ex = Assert.Throws<DbxException>(() => Editor.RemoveConnection("sk"));

        Assert.Equal("connection 'sk' no longer exists in the file", ex.Message);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void A_change_to_a_connection_in_an_empty_object_names_it_and_writes_nothing()
    {
        Write(Empty);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.UpdateConnection("sk", "Npgsql", "Host=x", "sk", "Npgsql", "Host=y"));

        Assert.Equal("connection 'sk' no longer exists in the file", ex.Message);
        AssertFile(Empty);
    }

    [Fact]
    public void Remove_of_a_missing_connection_is_an_error()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.RemoveConnection("gone"));

        Assert.Equal("connection 'gone' no longer exists in the file", ex.Message);
        AssertFile(Commented);
    }

    // ----- Saving queries -----

    [Fact]
    public void Save_a_new_query_is_appended_to_the_queries_of_the_connection()
    {
        Write(Commented);

        DbxConfig config = Editor.SaveQuery("prod", "recent", "select 2", null);

        Assert.Equal(new[] { "all", "by id", "recent" }, config.Find("prod")!.Queries.Select(q => q.Name));
        AssertFile(Replaced(
            Commented,
            "\"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } }\n",
            "\"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } },\n" +
            "              \"recent\": {\n" +
            "                  \"sql\": \"select 2\"\n" +
            "              }\n"));
    }

    [Fact]
    public void Save_a_new_query_creates_queries_when_the_connection_has_none()
    {
        Write(Commented);

        DbxConfig config = Editor.SaveQuery("dev", "q", "select 3", null);

        Assert.Equal(new[] { "q" }, config.Find("dev")!.Queries.Select(q => q.Name));
        // cfgedit writes the new block of an inline connection over several lines, inside the inline object.
        AssertFile(Replaced(
            Commented,
            "\"dev\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=dev\", \"variables\": { \"schema\": \"sk\" } }\n",
            Lines(
                "\"dev\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=dev\", \"variables\": { \"schema\": \"sk\" }, \"queries\": {",
                "        \"q\": {",
                "            \"sql\": \"select 3\"",
                "        }",
                "    } }")));
    }

    [Fact]
    public void Save_an_existing_query_replaces_only_its_sql()
    {
        Write(Commented);

        DbxConfig config = Editor.SaveQuery("prod", "by id", "select 4 from {{@id}}", "select {{@id}}");

        Assert.Equal("select 4 from {{@id}}", config.Find("prod")!.Queries[1].Sql);
        Assert.Equal("select 4 from {{@id}}", config.Find("prod")!.Queries[1].Sql);
        AssertFile(Replaced(Commented, "\"by id\": { \"sql\": \"select {{@id}}\"", "\"by id\": { \"sql\": \"select 4 from {{@id}}\""));
    }

    [Fact]
    public void Save_refuses_when_the_sql_changed_in_the_file()
    {
        Write(Commented);
        DateTime before = SetOldTime();

        DbxException ex = Assert.Throws<DbxException>(() => Editor.SaveQuery("prod", "all", "select 5", "select 9"));

        Assert.Equal("query 'all' of connection 'prod' was changed in the file since it was loaded; reload and try again", ex.Message);
        AssertFile(Commented);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public void Save_of_a_missing_query_with_an_expected_sql_names_it()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.SaveQuery("prod", "gone", "select 1", "select 1"));

        Assert.Equal("query 'gone' of connection 'prod' no longer exists in the file", ex.Message);
    }

    [Fact]
    public void Save_of_an_existing_query_as_new_is_refused()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.SaveQuery("prod", "all", "select 1", null));

        Assert.Equal("query 'all' already exists in connection 'prod'", ex.Message);
        AssertFile(Commented);
    }

    [Fact]
    public void Save_of_a_query_with_a_template_error_is_refused_and_writes_nothing()
    {
        Write(Commented);
        DateTime before = SetOldTime();

        DbxConfigException ex = Assert.Throws<DbxConfigException>(() => Editor.SaveQuery("prod", "bad", "select {{x", null));

        Assert.StartsWith("Configuration file '", ex.Message);
        AssertFile(Commented);
        Assert.Equal(before, File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public void Save_on_a_connection_that_is_gone_names_the_connection()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.SaveQuery("gone", "q", "select 1", null));

        Assert.Equal("connection 'gone' no longer exists in the file", ex.Message);
    }

    // ----- Parameters of a new query -----

    /// <summary>A plain JSON file with one connection and no queries, for the tests that read the saved JSON back.</summary>
    private const string Plain = """{"connections": {"prod": {"provider": "Npgsql", "connectionString": "Host=prod"}}}""";

    /// <summary>Each declaration form, with the JSON object it is written as.</summary>
    private static IReadOnlyList<(ParameterSpec Spec, string Json)> Forms => new (ParameterSpec, string)[]
    {
        (new ParameterSpec("p", ParameterType.Text, false, null, false), "{}"),
        (new ParameterSpec("p", ParameterType.Text, true, "admin", false), "{\"default\": \"admin\"}"),
        (new ParameterSpec("p", ParameterType.Text, true, string.Empty, false), "{\"default\": \"\"}"),
        (new ParameterSpec("p", ParameterType.Text, true, null, true), "{\"default\": null, \"nullable\": true}"),
        (new ParameterSpec("p", ParameterType.Int, true, 42L, false), "{\"type\": \"int\", \"default\": 42}"),
        (new ParameterSpec("p", ParameterType.Int, true, long.MinValue, false), "{\"type\": \"int\", \"default\": -9223372036854775808}"),
        (new ParameterSpec("p", ParameterType.Int, false, null, true), "{\"type\": \"int\", \"nullable\": true}"),
        (new ParameterSpec("p", ParameterType.Decimal, true, 1.50m, false), "{\"type\": \"decimal\", \"default\": 1.50}"),
        (new ParameterSpec("p", ParameterType.Decimal, true, -0.0001m, false), "{\"type\": \"decimal\", \"default\": -0.0001}"),
        (new ParameterSpec("p", ParameterType.Bool, true, true, false), "{\"type\": \"bool\", \"default\": true}"),
        (new ParameterSpec("p", ParameterType.Bool, true, false, false), "{\"type\": \"bool\", \"default\": false}"),
        (new ParameterSpec("p", ParameterType.Date, true, new DateOnly(2026, 3, 4), false), "{\"type\": \"date\", \"default\": \"2026-03-04\"}"),
        (new ParameterSpec("p", ParameterType.Date, false, null, true), "{\"type\": \"date\", \"nullable\": true}"),
        (new ParameterSpec("p", ParameterType.DateTime, true, new DateTime(2026, 3, 4, 5, 6, 7), false), "{\"type\": \"datetime\", \"default\": \"2026-03-04T05:06:07\"}"),
        (new ParameterSpec("p", ParameterType.DateTime, true, new DateTime(2026, 3, 4, 5, 6, 7, 500), false), "{\"type\": \"datetime\", \"default\": \"2026-03-04T05:06:07.5\"}"),
        (new ParameterSpec("p", ParameterType.DateTime, true, new DateTime(2026, 3, 4, 5, 6, 7).AddTicks(1), false), "{\"type\": \"datetime\", \"default\": \"2026-03-04T05:06:07.0000001\"}"),
        (new ParameterSpec("p", ParameterType.DateTime, true, null, true), "{\"type\": \"datetime\", \"default\": null, \"nullable\": true}"),
    };

    public static TheoryData<ParameterSpec, string> DeclarationForms()
    {
        var data = new TheoryData<ParameterSpec, string>();
        foreach ((ParameterSpec spec, string json) in Forms)
        {
            data.Add(spec, json);
        }

        return data;
    }

    private static JsonNode? SavedParameters(string path) =>
        JsonNode.Parse(File.ReadAllText(path))?["connections"]?["prod"]?["queries"]?["recent"]?["parameters"];

    [Fact]
    public void Save_a_new_query_with_parameters_writes_each_declaration_with_only_what_differs_from_the_defaults()
    {
        Write(Commented);

        DbxConfig config = Editor.SaveQuery(
            "prod",
            "recent",
            "select {{@schema}}.{{@table}} limit {{@n}}",
            null,
            [
                new ParameterSpec("schema", ParameterType.Text, true, "public", false),
                new ParameterSpec("table", ParameterType.Text, false, null, false),
                new ParameterSpec("n", ParameterType.Int, false, null, true),
            ]);

        Assert.Equal(new[] { "schema", "table", "n" }, config.Find("prod")!.Queries[2].Parameters.Select(parameter => parameter.Name));
        AssertFile(Replaced(
            Commented,
            "\"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } }\n",
            "\"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } },\n" +
            "              \"recent\": {\n" +
            "                  \"sql\": \"select {{@schema}}.{{@table}} limit {{@n}}\",\n" +
            "                  \"parameters\": {\n" +
            "                      \"schema\": {\n" +
            "                          \"default\": \"public\"\n" +
            "                      },\n" +
            "                      \"table\": {},\n" +
            "                      \"n\": {\n" +
            "                          \"type\": \"int\",\n" +
            "                          \"nullable\": true\n" +
            "                      }\n" +
            "                  }\n" +
            "              }\n"));
    }

    [Fact]
    public void Save_a_new_query_with_an_empty_parameter_list_writes_no_parameters()
    {
        Write(Commented);

        Editor.SaveQuery("prod", "recent", "select 2", null, []);

        AssertFile(Replaced(
            Commented,
            "\"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } }\n",
            "\"by id\": { \"sql\": \"select {{@id}}\", \"parameters\": { \"id\": { \"type\": \"int\", \"default\": 1 } } },\n" +
            "              \"recent\": {\n" +
            "                  \"sql\": \"select 2\"\n" +
            "              }\n"));
    }

    [Theory]
    [MemberData(nameof(DeclarationForms))]
    public void Each_declaration_form_is_written_as_its_json_object(ParameterSpec parameter, string json)
    {
        Write(Plain);

        Editor.SaveQuery("prod", "recent", "select {{@p}}", null, [parameter]);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), SavedParameters(FilePath)?["p"]));
    }

    [Fact]
    public void Every_declaration_form_reads_back_equal_to_the_given_one_through_the_loader()
    {
        Write(Plain);
        List<ParameterSpec> given = Forms.Select((form, index) => form.Spec with { Name = "p" + index }).ToList();

        Editor.SaveQuery("prod", "recent", "select 1", null, given);

        Assert.Equal(given, DbxConfigFile.Load(FilePath).Find("prod")!.Queries.Single(query => query.Name == "recent").Parameters);
    }

    [Fact]
    public void A_null_default_that_is_not_nullable_is_refused_and_writes_nothing()
    {
        Write(Commented);

        Assert.Throws<DbxConfigException>(() => Editor.SaveQuery(
            "prod", "recent", "select 1", null, [new ParameterSpec("p", ParameterType.Int, true, null, false)]));

        AssertFile(Commented);
    }

    [Fact]
    public void Parameters_for_an_existing_query_are_an_ArgumentException_and_nothing_is_written()
    {
        Write(Commented);

        Assert.Throws<ArgumentException>(() => Editor.SaveQuery("prod", "by id", "select 2", "select {{@id}}", []));
        Assert.Throws<ArgumentException>(() => Editor.SaveQuery(
            "prod", "by id", "select 2", "select {{@id}}", [new ParameterSpec("id", ParameterType.Int, false, null, false)]));

        AssertFile(Commented);
    }

    [Fact]
    public void Parameters_with_a_repeated_name_or_a_default_of_another_type_are_an_ArgumentException_and_nothing_is_written()
    {
        Write(Commented);

        Assert.Throws<ArgumentException>(() => Editor.SaveQuery(
            "prod", "recent", "select 1", null,
            [new ParameterSpec("p", ParameterType.Text, false, null, false), new ParameterSpec("p", ParameterType.Int, false, null, false)]));
        Assert.Throws<ArgumentException>(() => Editor.SaveQuery(
            "prod", "recent", "select 1", null, [new ParameterSpec("p", ParameterType.Int, true, "5", false)]));
        Assert.Throws<ArgumentException>(() => Editor.SaveQuery(
            "prod", "recent", "select 1", null, [new ParameterSpec("p", ParameterType.Text, true, new DateOnly(2026, 3, 4), false)]));

        AssertFile(Commented);
    }

    // ----- Renaming and removing queries -----

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Rename_query_changes_only_its_key(string layout, string text)
    {
        WriteLayout(layout, text);
        string expected = Replaced(text, "\"all\": {", "\"everything\": {");

        DbxConfig config = Editor.RenameQuery("prod", "all", "everything");

        Assert.Contains(config.Find("prod")!.Queries, q => q.Name == "everything");
        Assert.Equal(Bytes(expected, HasBom(layout)), OnDisk);
    }

    [Fact]
    public void Rename_query_to_an_existing_name_is_refused()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.RenameQuery("prod", "all", "by id"));

        Assert.Equal("query 'by id' already exists in connection 'prod'", ex.Message);
        AssertFile(Commented);
    }

    [Fact]
    public void Remove_query_deletes_only_that_query()
    {
        Write(Commented);

        DbxConfig config = Editor.RemoveQuery("prod", "all");

        Assert.Equal(new[] { "by id" }, config.Find("prod")!.Queries.Select(q => q.Name));
        AssertFile(Replaced(Commented, "              \"all\": { \"sql\": \"select 1\" },\n", string.Empty));
    }

    [Fact]
    public void Remove_of_a_missing_query_is_an_error()
    {
        Write(Commented);

        DbxException ex = Assert.Throws<DbxException>(() => Editor.RemoveQuery("prod", "gone"));

        Assert.Equal("query 'gone' of connection 'prod' no longer exists in the file", ex.Message);
    }

    // ----- Changes made by someone else between two edits -----

    [Fact]
    public void The_next_edit_applies_to_the_file_as_it_is_on_disk_and_keeps_outside_changes()
    {
        Write(Commented);
        var editor = Editor;
        editor.AddConnection("first", "Npgsql", "Host=first");

        string outside = Replaced(File.ReadAllText(FilePath), "// trailing comment", "// added by hand\n// trailing comment");
        outside = Replaced(outside, "\"dev\": {", "\"other\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=other\" },\n    \"dev\": {");
        File.WriteAllText(FilePath, outside, new UTF8Encoding(false));

        DbxConfig config = editor.SaveQuery("first", "q", "select 1", null);

        Assert.Equal(new[] { "prod", "other", "dev", "first" }, config.Connections.Select(c => c.Name));
        string text = File.ReadAllText(FilePath);
        Assert.Contains("// added by hand", text);
        Assert.Contains("\"other\": { \"provider\"", text);
        Assert.Equal(1, CountOf(text, "\"first\": {"));
    }

    // ----- Helpers for the tests above -----

    private static void ConnectionSpecCheck(DbxConfig config, string name, string provider, string connectionString)
    {
        ConnectionSpec connection = Assert.Single(config.Connections);
        Assert.Equal(name, connection.Name);
        Assert.Equal(provider, connection.Provider);
        Assert.Equal(connectionString, connection.ConnectionString);
    }

    /// <summary>Sets the file's modification time to a fixed past time, so that a write is visible as a change.</summary>
    private DateTime SetOldTime()
    {
        DateTime old = new(2001, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(FilePath, old);
        return old;
    }

    [Fact]
    public void CreateIfMissing_makes_the_folder_as_the_folders_of_the_user_are_made()
    {
        // UnixOwnership.CreateDirectory gives the folder to the user who ran sudo, which only root can show.
        string folder = Path.Combine(_folder, "made");
        var made = new List<string>();
        var editor = new DbxConfigEditor(Path.Combine(folder, "dbx.json"));
        Assert.Equal((Action<string>)Shared.Core.UnixOwnership.CreateDirectory, editor.CreateFolder);
        editor.CreateFolder = path =>
        {
            made.Add(path);
            Directory.CreateDirectory(path);
        };

        editor.CreateIfMissing();

        Assert.Equal([folder], made);
    }
}
