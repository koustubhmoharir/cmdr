using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// cfgedit's settings schema (<c>schemas/cfgedit-settings.schema.json</c>, embedded under its <c>$id</c>): it compiles, accepts the valid samples and
/// rejects the invalid ones, and agrees with the settings reader on the rules both state.
/// </summary>
public sealed class SettingsSchemaTests : IDisposable
{
    private const string SettingsSchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json";

    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")!;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-settings-schema-{Guid.NewGuid():N}");

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // A JSON string of an absolute path on this system, which the placeholder FILE stands for in the samples.
    private static string AbsoluteFile => JsonSerializer.Serialize(Path.Combine(Path.GetTempPath(), "cfgedit-settings-schema", "b.json"));

    private static string Expand(string sample) => sample.Replace("FILE", AbsoluteFile, StringComparison.Ordinal);

    private static JsonSchemaSet Schema() =>
        JsonSchemaSet.Load(new Uri(SettingsSchemaUri), new SchemaResolver([new EmbeddedSchemaSource()]));

    private static EvaluationResult Evaluate(string text)
    {
        Instance root = InstanceView.FromDocument(ModelTestSupport.Parse(text, Jsonc))!;
        return JsonSchemaEvaluator.Evaluate(Schema(), root);
    }

    [Fact]
    public void The_settings_schema_compiles_as_draft_07_from_the_embedded_document()
    {
        JsonSchemaSet set = Schema();

        Assert.Equal(SchemaDialect.Draft7, set.Dialect);
        Assert.Equal(new Uri(SettingsSchemaUri), set.Root);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"$schema\": \"https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json\"}")]
    [InlineData("{\"schemas\": []}")]
    [InlineData("{\"catalogs\": []}")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": null}]}")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": \"/x/y.schema.json\"}], \"catalogs\": [\"/x/catalog.json\"]}")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": \"https://example.test/s.json\"}]}")]
    [InlineData("{\"remoteHosts\": {}}")]
    [InlineData("{\"remoteHosts\": {\"www.schemastore.org\": \"allow\", \"example.test\": \"deny\"}}")]
    [InlineData("{\"catalogs\": [\"https://www.schemastore.org/api/json/catalog.json\"]}")]
    [InlineData("// comments are allowed\n{ /* and so are these */ \"catalogs\": [\"c.json\"] }")]
    public void A_valid_settings_file_is_accepted(string sample)
    {
        EvaluationResult result = Evaluate(Expand(sample));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(error => error.Keyword)));
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"$schema\": 1}")]
    [InlineData("{\"schemas\": {}}")]
    [InlineData("{\"schemas\": [\"x\"]}")]
    [InlineData("{\"schemas\": [{\"schema\": null}]}")]
    [InlineData("{\"schemas\": [{\"file\": FILE}]}")]
    [InlineData("{\"schemas\": [{\"file\": 1, \"schema\": null}]}")]
    [InlineData("{\"schemas\": [{\"file\": \"\", \"schema\": null}]}")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": 1}]}")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": \"\"}]}")]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": null, \"extra\": 1}]}")]
    [InlineData("{\"catalogs\": \"c.json\"}")]
    [InlineData("{\"catalogs\": [1]}")]
    [InlineData("{\"catalogs\": [\"\"]}")]
    [InlineData("{\"remoteHosts\": {\"example.test\": \"maybe\"}}")]
    [InlineData("{\"remoteHosts\": {\"example.test\": true}}")]
    [InlineData("{\"remoteHosts\": {\"\": \"allow\"}}")]
    [InlineData("{\"remoteHosts\": [\"example.test\"]}")]
    [InlineData("{\"remoteHosts\": \"allow\"}")]
    [InlineData("{\"unknown\": true}")]
    public void An_invalid_settings_file_is_rejected(string sample)
    {
        EvaluationResult result = Evaluate(Expand(sample));

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void An_unknown_member_of_a_pick_is_reported_by_additional_properties()
    {
        EvaluationResult result = Evaluate(Expand("{\"schemas\": [{\"file\": FILE, \"schema\": null, \"extra\": 1}]}"));

        SchemaError error = Assert.Single(result.Errors);
        Assert.Equal("additionalProperties", error.Keyword);
    }

    // The samples that both the schema and the reader judge by the same rule. Unknown members are not here: the reader ignores them so that
    // a newer file still loads, and the schema rejects them so that an editor says so. A relative file is not here: the schema cannot say
    // that a path is absolute.
    [Theory]
    [InlineData("{}", true)]
    [InlineData("{\"schemas\": []}", true)]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": null}]}", true)]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": \"/x/y.schema.json\"}]}", true)]
    [InlineData("{\"catalogs\": [\"c.json\"]}", true)]
    [InlineData("{\"recentSchemas\": []}", true)]
    [InlineData("{\"recentSchemas\": [\"/x/y.schema.json\", \"https://example.test/s.json\"]}", true)]
    [InlineData("{\"recentSchemas\": \"x\"}", false)]
    [InlineData("{\"recentSchemas\": [1]}", false)]
    [InlineData("{\"recentSchemas\": [\"\"]}", false)]
    [InlineData("{\"recentSchemas\": [\"1\",\"2\",\"3\",\"4\",\"5\",\"6\",\"7\",\"8\",\"9\",\"10\",\"11\"]}", false)]
    [InlineData("{\"$schema\": 1}", false)]
    [InlineData("[]", false)]
    [InlineData("{\"schemas\": {}}", false)]
    [InlineData("{\"schemas\": [\"x\"]}", false)]
    [InlineData("{\"schemas\": [{\"schema\": null}]}", false)]
    [InlineData("{\"schemas\": [{\"file\": FILE}]}", false)]
    [InlineData("{\"schemas\": [{\"file\": 1, \"schema\": null}]}", false)]
    [InlineData("{\"schemas\": [{\"file\": \"\", \"schema\": null}]}", false)]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": 1}]}", false)]
    [InlineData("{\"schemas\": [{\"file\": FILE, \"schema\": \"\"}]}", false)]
    [InlineData("{\"catalogs\": \"c.json\"}", false)]
    [InlineData("{\"catalogs\": [1]}", false)]
    [InlineData("{\"catalogs\": [\"\"]}", false)]
    [InlineData("{\"remoteHosts\": {}}", true)]
    [InlineData("{\"remoteHosts\": {\"example.test\": \"allow\", \"Other.test\": \"deny\"}}", true)]
    [InlineData("{\"remoteHosts\": {\"example.test\": \"maybe\"}}", false)]
    [InlineData("{\"remoteHosts\": {\"example.test\": true}}", false)]
    [InlineData("{\"remoteHosts\": {\"\": \"allow\"}}", false)]
    [InlineData("{\"remoteHosts\": [\"example.test\"]}", false)]
    [InlineData("{\"remoteHosts\": \"allow\"}", false)]
    public void The_schema_and_the_reader_agree_on_the_rules_they_share(string sample, bool valid)
    {
        string text = Expand(sample);
        Directory.CreateDirectory(_folder);
        string path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, text);

        bool schemaValid = Evaluate(text).IsValid;
        bool readerValid = CfgeditSettings.Load(path).Problem is null;

        Assert.Equal(valid, schemaValid);
        Assert.Equal(valid, readerValid);
    }
}
