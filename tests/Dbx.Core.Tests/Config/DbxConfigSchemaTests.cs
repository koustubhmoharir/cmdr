using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Shared.Core;

namespace Dbx.Core.Tests.Config;

/// <summary>
/// dbx's configuration schema (<c>schemas/dbx-config.schema.json</c>, copied to the test output). Two oracles keep it in step with the
/// loader: the loader's own member tables (drift, read by reflection, since the loader walks the document rather than deserializing it),
/// and the loader itself on a corpus of samples (agreement). The schema is compiled and evaluated by cfgedit's engine, the one that reads
/// it in the editor; it is served by <see cref="EmbeddedSchemaSource"/>. The loader is <see cref="DbxConfigFile.Parse"/>.
/// </summary>
public class DbxConfigSchemaTests
{
    private const string SchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json";

    private static readonly JsonObject SchemaRoot =
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "dbx-config.schema.json")))!;

    private static readonly JsonSchemaSet Schema =
        JsonSchemaSet.Load(new Uri(SchemaUri), new SchemaResolver([new EmbeddedSchemaSource()]));

    // ---- The document and its members ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_schema_declares_its_id_draft_07_and_the_embedded_source_serves_it()
    {
        Assert.Equal("http://json-schema.org/draft-07/schema#", SchemaRoot["$schema"]!.GetValue<string>());
        Assert.Equal(SchemaUri, SchemaRoot["$id"]!.GetValue<string>());
        Assert.Equal(SchemaUri, DbxConfig.SchemaUri);
        Assert.Equal(SchemaDialect.Draft7, Schema.Dialect);
        Assert.Equal("dbx configuration", SchemaRoot["title"]!.GetValue<string>());
    }

    [Fact]
    public void The_root_members_are_the_loader_root_members()
    {
        Assert.Equal(LoaderSet("RootMembers"), SchemaProperties(SchemaRoot));
    }

    [Fact]
    public void The_secrets_and_aws_members_are_the_loader_members()
    {
        JsonObject secrets = Definition("secrets");
        Assert.Equal(LoaderSet("SecretsMembers"), SchemaProperties(secrets));
        Assert.Equal(LoaderSet("AwsMembers"), SchemaProperties(Definition("awsSecrets")));
    }

    [Fact]
    public void The_connection_members_and_required_members_are_the_loader_members()
    {
        JsonObject connection = Definition("connection");

        Assert.Equal(LoaderSet("ConnectionMembers"), SchemaProperties(connection));
        Assert.Equal(new[] { "connectionString", "provider" }, Required(connection).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void The_query_members_and_required_members_are_the_loader_members()
    {
        JsonObject query = Definition("query");

        Assert.Equal(LoaderSet("QueryMembers"), SchemaProperties(query));
        Assert.Equal(new[] { "sql" }, Required(query));
    }

    [Fact]
    public void The_parameter_members_are_the_loader_members_and_the_types_are_its_type_names()
    {
        JsonObject parameter = Definition("parameter");

        Assert.Equal(LoaderSet("ParameterMembers"), SchemaProperties(parameter));
        Assert.Equal(
            LoaderTypeNames().OrderBy(name => name, StringComparer.Ordinal),
            EnumOf(parameter["properties"]!["type"]!.AsObject()).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void The_provider_names_are_the_known_providers_in_the_enum_and_matched_in_any_case()
    {
        JsonArray branches = Definition("connection")["properties"]!["provider"]!["anyOf"]!.AsArray();
        string[] names = KnownProviders.All.Select(provider => provider.InvariantName).ToArray();

        Assert.Equal(names, EnumOf(branches[0]!.AsObject()));
        string pattern = branches[1]!["pattern"]!.GetValue<string>();
        foreach (string name in names)
        {
            foreach (string spelling in new[] { name, name.ToUpperInvariant(), name.ToLowerInvariant() })
            {
                Assert.Matches(pattern, spelling);
            }
        }

        Assert.DoesNotMatch(pattern, "Oracle");
        Assert.DoesNotMatch(pattern, "Npgsq");
    }

    [Fact]
    public void The_names_of_connections_queries_variables_and_parameters_are_not_empty_and_have_no_control_characters()
    {
        string pattern = Definition("name")["pattern"]!.GetValue<string>();

        Assert.Equal(1, Definition("name")["minLength"]!.GetValue<int>());
        Assert.Matches(pattern, "Sk dev é\U0001F600");
        Assert.DoesNotMatch(pattern, "a\u0000b");
        Assert.DoesNotMatch(pattern, "a\u0007b");
        Assert.DoesNotMatch(pattern, "a\u009fb");
        Assert.DoesNotMatch(pattern, "\n");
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

    // ---- Agreement: the loader against the schema ----------------------------------------------------------------------------------
    //
    // Each sample is judged by the loader (DbxConfigFile.Parse: it parses and validates everything and runs nothing) and by the schema
    // (cfgedit's evaluator). Both must give the same verdict. The rules the schema cannot state are in Known_differences: each is refused
    // by the loader for that rule alone and accepted by the schema.

    private const string Good = """ "provider": "Npgsql", "connectionString": "Host=postgres" """;

    /// <summary>A document with one connection named c, whose members are the good members plus <paramref name="extra"/>.</summary>
    private static string Conn(string extra) => "{\"connections\": {\"c\": {" + Good + (extra.Length == 0 ? string.Empty : ", " + extra) + "}}}";

    /// <summary>A document with one connection named c that has a query named q, whose members are <paramref name="query"/>.</summary>
    private static string Query(string query) => Conn($"\"queries\": {{\"q\": {{{query}}}}}");

    /// <summary>A document with one connection and one query with one parameter p, whose members are <paramref name="parameter"/>.</summary>
    private static string Param(string parameter) => Query($"\"sql\": \"select @p\", \"parameters\": {{\"p\": {{{parameter}}}}}");

    public static TheoryData<string, bool> Corpus() => new()
    {
        // The document, its root members and the secrets.
        { "{}", true },
        { "[]", false },
        { "null", false },
        { """{"$schema": "https://example.test/dbx.schema.json"}""", true },
        { """{"$schema": null}""", false },
        { """{"$schema": 1}""", false },
        { """{"x": 1}""", false },
        { """{"Connections": {}}""", false },
        { """{"connections": null}""", false },
        { """{"connections": []}""", false },
        { """{"connections": {}}""", true },
        { """{"secrets": {"aws": {"region": "ap-south-1"}}}""", true },
        { """{"secrets": {"aws": {"region": "   "}}}""", true },
        { """{"secrets": {"aws": {"region": 1}}}""", false },
        { """{"secrets": {"aws": {"x": 1}}}""", false },
        { """{"secrets": {"gcp": {}}}""", false },
        { """{"secrets": 1}""", false },

        // Connection names and members.
        { """{"connections": {"": {"provider": "Npgsql", "connectionString": "Host=a"}}}""", false },
        { "{\"connections\": {\"a\\u0001b\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\"}}}", false },
        { "{\"connections\": {\"a\\u0000b\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\"}}}", false },
        { "{\"connections\": {\"a\\u00e9\\ud83d\\ude00 b\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a\"}}}", true },
        { Conn(""), true },
        { Conn("\"variables\": {\"a\": \"1\"}"), true },
        { Conn("\"x\": 1"), false },
        { "{\"connections\": {\"c\": {\"connectionString\": \"Host=a\"}}}", false },
        { "{\"connections\": {\"c\": {\"provider\": \"Npgsql\"}}}", false },
        { "{\"connections\": {\"c\": {\"provider\": \"npgsql\", \"connectionString\": \"Host=a\"}}}", true },
        { "{\"connections\": {\"c\": {\"provider\": \"MICROSOFT.DATA.SQLCLIENT\", \"connectionString\": \"Server=a\"}}}", true },
        { "{\"connections\": {\"c\": {\"provider\": \"Oracle\", \"connectionString\": \"Host=a\"}}}", false },
        { "{\"connections\": {\"c\": {\"provider\": 1, \"connectionString\": \"Host=a\"}}}", false },
        { "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": 5}}}", false },
        { "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"\"}}}", false },

        // Variables and queries.
        { Conn("\"variables\": {\"a\": 1}"), false },
        { Conn("\"variables\": {\"\": \"1\"}"), false },
        { Conn("\"variables\": []"), false },
        { Query("\"sql\": \"select 1\""), true },
        { Query(""), false },
        { Query("\"sql\": 1"), false },
        { Query("\"sql\": \"select 1\", \"y\": 1"), false },
        { Conn("\"queries\": {\"\": {\"sql\": \"select 1\"}}"), false },
        { Conn("\"queries\": []"), false },

        // Parameters: types, defaults and nullable.
        { Param(""), true },
        { Param("\"type\": \"text\", \"default\": \"x\""), true },
        { Param("\"type\": \"text\", \"default\": 5"), false },
        { Param("\"default\": \"x\""), true },
        { Param("\"default\": 5"), false },
        { Param("\"type\": \"uuid\""), false },
        { Param("\"type\": 1"), false },
        { Param("\"type\": \"int\", \"default\": 5"), true },
        { Param("\"type\": \"int\", \"default\": \"5\""), false },
        { Param("\"type\": \"int\", \"default\": 1.5"), false },
        { Param("\"type\": \"decimal\", \"default\": 1.5"), true },
        { Param("\"type\": \"decimal\", \"default\": \"1.5\""), false },
        { Param("\"type\": \"bool\", \"default\": true"), true },
        { Param("\"type\": \"bool\", \"default\": 1"), false },
        { Param("\"type\": \"date\", \"default\": \"2026-12-05\""), true },
        { Param("\"type\": \"date\", \"default\": \"2026/12/05\""), false },
        { Param("\"type\": \"datetime\", \"default\": \"2026-12-05T10:20:30.123\""), true },
        { Param("\"type\": \"datetime\", \"default\": \"2026-12-05 10:20:30\""), false },
        { Param("\"default\": null"), false },
        { Param("\"default\": null, \"nullable\": true"), true },
        { Param("\"type\": \"int\", \"default\": null, \"nullable\": true"), true },
        { Param("\"nullable\": \"yes\""), false },
        { Param("\"nullable\": true"), true },
        { Param("\"x\": 1"), false },
        { Param("\"default\": {}"), false },
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void The_loader_and_the_schema_agree_on_each_sample(string sample, bool valid)
    {
        Assert.Equal(valid, LoaderAccepts(sample));
        Assert.Equal(valid, SchemaAccepts(sample).IsValid);
    }

    // The rules the schema cannot state: refused by the loader, accepted by the schema. The loader's message is the one the rule gives.
    public static TheoryData<string, string> Known_differences() => new()
    {
        // JSON Schema's "integer" takes 1.0 as an integer; the loader's int reader does not.
        { Param("\"type\": \"int\", \"default\": 1.0"), "expected a whole number" },

        // The 64-bit range and the decimal range: the schema has no bounds for them.
        { Param("\"type\": \"int\", \"default\": 9223372036854775808"), "expected a whole number" },
        { Param("\"type\": \"decimal\", \"default\": 1e40"), "expected a number in the range of the decimal type" },

        // Calendar dates: the schema checks the shape, not that the date exists.
        { Param("\"type\": \"date\", \"default\": \"2026-02-30\""), "expected a date in yyyy-MM-dd form" },
        { Param("\"type\": \"datetime\", \"default\": \"2026-02-30T10:00:00\""), "expected a date and time" },

        // Connection strings: only the builder can read them, and the placeholders are checked by the loader.
        { "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password\"}}}", "is not a valid connection string" },
        { "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=${aws-secret:x\"}}}", "AWS secret placeholder without a closing" },
        { "{\"connections\": {\"c\": {\"provider\": \"Npgsql\", \"connectionString\": \"Host=a;Password=${aws-secret:dev/db#password}\"}}}", "is given by name" },

        // The SQL template and the variables it uses.
        { Query("\"sql\": \"select {{x\""), "unclosed placeholder" },
        { Query("\"sql\": \"select {{.nope}}\""), "does not define in variables" },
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

    [Fact]
    public void The_configuration_example_of_the_design_document_is_valid_to_both()
    {
        const string example = """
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

        Assert.True(SchemaAccepts(example).IsValid);
        Assert.True(LoaderAccepts(example));
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------------------------------

    private static JsonObject Definition(string name) => (JsonObject)SchemaRoot["definitions"]![name]!;

    /// <summary>The property names of an object schema, as a set.</summary>
    private static HashSet<string> SchemaProperties(JsonObject schemaObject) =>
        schemaObject["properties"]!.AsObject().Select(property => property.Key).ToHashSet(StringComparer.Ordinal);

    private static string[] Required(JsonObject schemaObject) =>
        schemaObject["required"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray();

    private static string[] EnumOf(JsonObject schemaObject) =>
        schemaObject["enum"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray();

    /// <summary>The loader's member table, read by reflection from the loader class: the tables are private to it.</summary>
    private static HashSet<string> LoaderSet(string field) =>
        ((IEnumerable<string>)LoaderField(field).GetValue(null)!).ToHashSet(StringComparer.Ordinal);

    /// <summary>The loader's parameter type names, read the same way.</summary>
    private static string[] LoaderTypeNames() =>
        ((IDictionary)LoaderField("ParameterTypes").GetValue(null)!).Keys.Cast<string>().ToArray();

    private static FieldInfo LoaderField(string name) =>
        typeof(DbxConfigLoader).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"The loader has no {name} table.");

    // The conditional sub-schemas of the parameter's defaults are constraints on the parameter's members, not members of their own.
    private static readonly HashSet<string> ConditionalKeywords = new(StringComparer.Ordinal) { "allOf", "if", "then", "else" };

    /// <summary>Every object of the schema that has properties, with its path, walking the schema's nodes.</summary>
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
                if (ConditionalKeywords.Contains(child.Key))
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

    // True when the file reads (parses and validates, runs nothing).
    private static bool LoaderAccepts(string text) => LoaderError(text) is null;

    // The loader's message for a file that does not read, or null when it reads.
    private static string? LoaderError(string text)
    {
        try
        {
            _ = DbxConfigFile.Parse(ConfigFixtures.FilePath, text);
            return null;
        }
        catch (DbxConfigException ex)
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
