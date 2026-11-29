using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The guide over the real cmdr schema (the embedded copy): the Command and Group variants of a group's items, their skeletons, and the root
/// suggestions of a config that has its <c>$schema</c>. Every expected value is written out from the schema.
/// </summary>
public sealed class CmdrSchemaGuideTests
{
    private const string CmdrUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json";

    private const string Config = """
        {
          "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json",
          "groups": [ { "name": "g", "items": [ { "name": "a", "program": "x" } ] } ]
        }
        """;

    private static SchemaGuide Guide(string json)
    {
        var resolver = new SchemaResolver([new EmbeddedSchemaSource()]);
        DocumentSchema loaded = DocumentSchema.Load(new SchemaChoice(new Uri(CmdrUri), SchemaOrigin.File, null, null), resolver);
        return loaded.Guide(ModelTestSupport.Parse(json, Formats.FromName("json")!)) ?? throw new InvalidOperationException("the cmdr schema has no guide");
    }

    [Fact]
    public void The_items_of_a_group_give_a_command_variant_and_a_group_variant_with_their_required_names()
    {
        ChildSuggestions children = Guide(Config).Children("/groups/0/items");

        Assert.Equal(new[] { "Command", "Group" }, children.Variants.Select(variant => variant.Title));
        Assert.Equal(new[] { "name", "program" }, children.Variants[0].Required.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(new[] { "items", "name" }, children.Variants[1].Required.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void Each_variant_skeleton_has_its_required_names()
    {
        SchemaGuide guide = Guide(Config);
        ChildSuggestions children = guide.Children("/groups/0/items");

        NewValue? command = guide.Skeleton("/groups/0/items/1", children.Variants[0].Help);
        NewValue? group = guide.Skeleton("/groups/0/items/1", children.Variants[1].Help);

        Assert.NotNull(command);
        Assert.NotNull(group);
        // In the order the schema declares them: the Command's program is declared after its name, although its branch requires it.
        Assert.Equal(new[] { "name", "program" }, command.Members.Select(member => member.Key));
        Assert.Equal(new[] { "name", "items" }, group.Members.Select(member => member.Key));
    }

    [Fact]
    public void Each_variant_gives_the_description_of_its_own_branch_not_the_enclosing_item()
    {
        ChildSuggestions children = Guide(Config).Children("/groups/0/items");

        Assert.Equal("A command: a managed process with a program.", children.Variants[0].Help.Description);
        Assert.Equal("A nested group of commands and groups.", children.Variants[1].Help.Description);
        Assert.Equal("An entry of a group's items: a command (it has program) or a nested group (it has items, and no program).", children.Item!.Description);
    }

    [Fact]
    public void A_root_that_has_the_schema_key_does_not_suggest_it()
    {
        ChildSuggestions children = Guide(Config).Children(string.Empty);

        Assert.DoesNotContain("$schema", children.Suggestions.Select(suggestion => suggestion.Name));
        Assert.DoesNotContain("$schema", children.MissingRequired);
    }

    [Fact]
    public void A_root_that_lacks_the_schema_key_suggests_it()
    {
        ChildSuggestions children = Guide("""{"groups": []}""").Children(string.Empty);

        Assert.Contains("$schema", children.Suggestions.Select(suggestion => suggestion.Name));
    }
}
