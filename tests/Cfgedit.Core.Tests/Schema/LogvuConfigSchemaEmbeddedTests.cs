using System.Text.Json.Nodes;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// logvu's configuration schema (<c>schemas/logvu-config.schema.json</c>), embedded under its <c>$id</c>: the resolver serves it at that URI
/// without the network, and it compiles as draft-07. The rules it states are tested in the Logvu.Core.Tests project, which owns the model.
/// </summary>
public sealed class LogvuConfigSchemaEmbeddedTests
{
    private const string LogvuConfigSchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/logvu-config.schema.json";

    [Fact]
    public void The_embedded_source_serves_the_schema_under_its_id()
    {
        string? text = new EmbeddedSchemaSource().Load(new Uri(LogvuConfigSchemaUri));

        Assert.NotNull(text);
        JsonNode document = JsonNode.Parse(text)!;
        Assert.Equal(LogvuConfigSchemaUri, document["$id"]!.GetValue<string>());
        Assert.Equal("logvu configuration", document["title"]!.GetValue<string>());
    }

    [Fact]
    public void The_logvu_configuration_schema_compiles_as_draft_07_from_the_embedded_document()
    {
        JsonSchemaSet set = JsonSchemaSet.Load(new Uri(LogvuConfigSchemaUri), new SchemaResolver([new EmbeddedSchemaSource()]));

        Assert.Equal(SchemaDialect.Draft7, set.Dialect);
        Assert.Equal(new Uri(LogvuConfigSchemaUri), set.Root);
    }
}
