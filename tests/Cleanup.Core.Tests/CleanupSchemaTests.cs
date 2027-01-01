using System.Text;
using System.Text.Json.Nodes;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>
/// The cleanup schema (<c>schemas/cleanup-config.schema.json</c>, copied to the test output). It is kept in step with the registry of categories
/// (members, which of them each takes, defaults) and with the loader, on a corpus of samples: the loader and cfgedit's JSON Schema engine must
/// accept and refuse the same texts. The schema is served from the test output, as cfgedit has no embedded copy of it.
/// </summary>
public class CleanupSchemaTests
{
    private const string SchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cleanup-config.schema.json";

    private static readonly JsonObject SchemaRoot =
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cleanup-config.schema.json")))!;

    private static readonly JsonSchemaSet Schema =
        JsonSchemaSet.Load(new Uri(SchemaUri), new SchemaResolver([new FileSchemaSource(), new EmbeddedSchemaSource()]));

    [Fact]
    public void The_schema_declares_its_id_and_draft_07_and_forbids_unknown_members()
    {
        Assert.Equal(SchemaUri, SchemaRoot["$id"]!.GetValue<string>());
        Assert.Equal("http://json-schema.org/draft-07/schema#", SchemaRoot["$schema"]!.GetValue<string>());
        Assert.False(SchemaRoot["additionalProperties"]!.GetValue<bool>());
    }

    [Fact]
    public void The_schema_lists_every_category_of_the_registry_and_no_other()
    {
        JsonObject categories = (JsonObject)SchemaRoot["properties"]!["categories"]!["properties"]!;

        Assert.Equal(CleanupCategories.All.Select(c => c.Id).OrderBy(id => id, StringComparer.Ordinal), categories.Select(p => p.Key).OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void Each_category_takes_exactly_the_members_the_registry_says_it_takes()
    {
        JsonObject categories = (JsonObject)SchemaRoot["properties"]!["categories"]!["properties"]!;

        foreach (CleanupCategory category in CleanupCategories.All)
        {
            string reference = categories[category.Id]!["$ref"]!.GetValue<string>();
            JsonObject members = (JsonObject)Definition(reference)["properties"]!;

            Assert.Equal(category.TakesIdle, members.ContainsKey("idle"));
            Assert.Equal(category.TakesLargeIdle, members.ContainsKey("largeIdle"));
            Assert.Equal(category.TakesLargeIdle, members.ContainsKey("largeSize"));
            Assert.True(members.ContainsKey("enabled"));
            Assert.True(members.ContainsKey("selected"));
            Assert.True(members.ContainsKey("folders"));
        }
    }

    [Fact]
    public void The_defaults_the_schema_names_are_the_defaults_of_the_go_build_cache()
    {
        JsonObject members = (JsonObject)Definition("#/definitions/categoryBuildCache")["properties"]!;
        CleanupCategory cache = CleanupCategories.Find("goBuildCache")!;

        Assert.Equal("2d", members["idle"]!["default"]!.GetValue<string>());
        Assert.Equal("4h", members["largeIdle"]!["default"]!.GetValue<string>());
        Assert.Equal("20MB", members["largeSize"]!["default"]!.GetValue<string>());
        Assert.Equal(TimeSpan.FromDays(2), cache.DefaultIdle);
        Assert.Equal(TimeSpan.FromHours(4), cache.DefaultLargeIdle);
        Assert.Equal(20L * 1024 * 1024, cache.DefaultLargeSize);
    }

    [Fact]
    public void Every_member_the_user_writes_has_a_description()
    {
        var members = new List<(string Name, JsonObject Node)>();
        foreach (KeyValuePair<string, JsonNode?> member in (JsonObject)SchemaRoot["properties"]!)
        {
            members.Add((member.Key, (JsonObject)member.Value!));
        }

        foreach (KeyValuePair<string, JsonNode?> definition in (JsonObject)SchemaRoot["definitions"]!)
        {
            if (definition.Value is JsonObject { } body && body["properties"] is JsonObject properties)
            {
                foreach (KeyValuePair<string, JsonNode?> member in properties)
                {
                    members.Add(($"{definition.Key}.{member.Key}", (JsonObject)member.Value!));
                }
            }
        }

        foreach ((string name, JsonObject node) in members)
        {
            Assert.True(node.ContainsKey("description"), $"{name} has no description.");
        }
    }

    public static IEnumerable<object[]> Samples()
    {
        yield return [ "{}", true ];
        yield return [ "{ \"allowed\": [\"/srv/x\", \"C:\\\\work\", \"C:/data/\", \"~/keep\"] }", true ];
        foreach (string path in new[] { "relative", ".", "./", "..", "./a/b", "../a", "../../a/", "a/b", "a b/c", "./~x" })
        {
            yield return [ $"{{ \"allowed\": [\"{path}\"] }}", true ];
            yield return [ $"{{ \"excluded\": [\"{path}\"] }}", true ];
            yield return [ $"{{ \"categories\": {{ \"testOutput\": {{ \"folders\": [\"{path}\", \"{path}/*/bin\"] }} }} }}", !path.EndsWith('/') ];
        }

        foreach (string path in new[] { "", " ", "a/../b", "a/.", "a//b", "a/*", "~", "~x", "C:a", "a\\\\b", "a/b:c", "a/b?" })
        {
            yield return [ $"{{ \"allowed\": [\"{path}\"] }}", false ];
        }

        yield return [ "{ \"allowed\": [\"/\"] }", false ];
        yield return [ "{ \"allowed\": [\"~/\"] }", false ];
        yield return [ "{ \"allowed\": [\"/a/*\"] }", false ];
        yield return [ "{ \"allowed\": [\"/a//b\"] }", false ];
        yield return [ "{ \"allowed\": [\"/a/../b\"] }", false ];
        yield return [ "{ \"excluded\": [\"XldrHelper\", \"*.tmp\", \"/x/keep\", \"C:\\\\Users\\\\x\\\\keep\"] }", true ];
        yield return [ "{ \"excluded\": [\"a/b\"] }", true ];
        yield return [ "{ \"categories\": { \"noSuchCategory\": { \"enabled\": true } } }", false ];
        yield return [ "{ \"categories\": { \"goBuildCache\": { \"idle\": \"2d\", \"largeIdle\": \"4h\", \"largeSize\": \"20MB\" } } }", true ];
        yield return [ "{ \"categories\": { \"goBuildCache\": { \"largeSize\": \"20mb\" } } }", false ];
        yield return [ "{ \"categories\": { \"goBuildCache\": { \"idle\": \"0d\" } } }", false ];
        yield return [ "{ \"categories\": { \"goBuildCache\": { \"idle\": \"1000000000d\" } } }", false ];
        yield return [ "{ \"categories\": { \"dotnetPipes\": { \"idle\": \"1d\" } } }", false ];
        yield return [ "{ \"categories\": { \"goBuildTemp\": { \"largeSize\": \"20MB\" } } }", false ];
        yield return [ "{ \"categories\": { \"testOutput\": { \"folders\": [\"/srv/*/bin\", \"~/projects/*\", \"C:\\\\Projects\\\\*\\\\\"] } } }", true ];
        yield return [ "{ \"categories\": { \"testOutput\": { \"folders\": [\"/srv/?/bin\"] } } }", false ];
        yield return [ "{ \"categories\": { \"npmCache\": { \"enabled\": \"yes\" } } }", false ];
        yield return [ "{ \"categories\": { \"npmCache\": { \"enabled\": false, \"selected\": true } } }", true ];
        yield return [ "{ \"categories\": { \"sqlServerLogs\": { \"enabled\": true, \"selected\": true, \"folders\": [\"/srv/sql\"] } } }", true ];
        yield return [ "{ \"categories\": { \"sqlServerLogs\": { \"idle\": \"1d\" } } }", false ];
        yield return [ "{ \"version\": 1 }", true ];
        yield return [ "{ \"version\": 2 }", false ];
        yield return [ "{ \"$schema\": \"x\", \"alowed\": [] }", false ];
    }

    /// <summary>The loader and the schema agree on every sample: both accept it or both refuse it.</summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void The_loader_and_the_schema_agree_on_each_sample(string text, bool valid)
    {
        bool loaderAccepts = LoaderAccepts(text);
        bool schemaAccepts = SchemaAccepts(text).IsValid;

        Assert.Equal(valid, loaderAccepts);
        Assert.Equal(valid, schemaAccepts);
    }

    private static bool LoaderAccepts(string text)
    {
        try
        {
            _ = CleanupConfigLoader.Read("/x/y/z/w/cleanup.json", text);
            return true;
        }
        catch (CleanupConfigException)
        {
            return false;
        }
    }

    private static EvaluationResult SchemaAccepts(string text)
    {
        ConfigDocument document = ConfigDocument.Parse(SourceText.Create(text, Encoding.UTF8, false), Formats.FromName("jsonc")!);
        Instance root = InstanceView.FromDocument(document)!;
        return JsonSchemaEvaluator.Evaluate(Schema, root);
    }

    private static JsonObject Definition(string reference)
    {
        string name = reference.Replace("#/definitions/", string.Empty, StringComparison.Ordinal);
        return (JsonObject)SchemaRoot["definitions"]![name]!;
    }

    private static IEnumerable<(string Path, JsonObject Node)> Nodes(JsonNode node, string path)
    {
        if (node is JsonObject obj)
        {
            yield return (path, obj);
            foreach (KeyValuePair<string, JsonNode?> child in obj)
            {
                if (child.Value is not null && child.Key is not "$schema" and not "$id")
                {
                    foreach (var below in Nodes(child.Value, path + "/" + child.Key))
                    {
                        yield return below;
                    }
                }
            }
        }
        else if (node is JsonArray array)
        {
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i] is not null)
                {
                    foreach (var below in Nodes(array[i]!, path + "/" + i))
                    {
                        yield return below;
                    }
                }
            }
        }
    }

    /// <summary>Serves the cleanup schema from the test output, under its id. Other documents come from cfgedit's embedded copies.</summary>
    private sealed class FileSchemaSource : ISchemaSource
    {
        public string? Load(Uri uri) =>
            uri.AbsoluteUri == SchemaUri ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cleanup-config.schema.json")) : null;
    }
}
