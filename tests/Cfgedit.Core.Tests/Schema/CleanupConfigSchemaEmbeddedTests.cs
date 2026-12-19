using System.Text.Json.Nodes;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The cleanup configuration schema (<c>schemas/cleanup-config.schema.json</c>), embedded under its <c>$id</c>: the resolver serves it at that URI
/// without the network, and it compiles as draft-07. The rules it states are tested in the Cleanup.Core.Tests project, which owns the model.
/// </summary>
public sealed class CleanupConfigSchemaEmbeddedTests
{
    private const string CleanupConfigSchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cleanup-config.schema.json";

    [Fact]
    public void The_embedded_source_serves_the_schema_under_its_id()
    {
        string? text = new EmbeddedSchemaSource().Load(new Uri(CleanupConfigSchemaUri));

        Assert.NotNull(text);
        JsonNode document = JsonNode.Parse(text)!;
        Assert.Equal(CleanupConfigSchemaUri, document["$id"]!.GetValue<string>());
        Assert.Equal("Cleanup configuration", document["title"]!.GetValue<string>());
    }

    [Fact]
    public void The_cleanup_configuration_schema_compiles_as_draft_07_from_the_embedded_document()
    {
        JsonSchemaSet set = JsonSchemaSet.Load(new Uri(CleanupConfigSchemaUri), new SchemaResolver([new EmbeddedSchemaSource()]));

        Assert.Equal(SchemaDialect.Draft7, set.Dialect);
        Assert.Equal(new Uri(CleanupConfigSchemaUri), set.Root);
    }
}
