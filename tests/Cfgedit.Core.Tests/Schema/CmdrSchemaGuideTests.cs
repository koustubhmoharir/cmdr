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

    // A document whose only group has one item: the item's JSON text replaces ITEM.
    private static SchemaGuide ItemGuide(string item) =>
        Guide(ItemDocument.Replace("ITEM", item));

    private const string ItemDocument = """
        {
          "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json",
          "groups": [ { "name": "g", "items": [ ITEM ] } ]
        }
        """;

    [Theory]
    [InlineData("""{ "name": "", "program": "" }""")]
    [InlineData("""{ "name": "a", "program": "x" }""")]
    public void A_command_item_program_is_helped_as_the_program_and_is_allowed(string item)
    {
        SchemaHelp help = ItemGuide(item).Help("/groups/0/items/0/program");

        // The Command branch allows program; the Group branch forbids it, and that branch is dropped (the value's program contradicts it).
        Assert.False(help.NotAllowed);
        Assert.Equal(new[] { "string" }, help.Types);
        Assert.Equal(new[] { JsonValueKind.String }, help.Kinds);
        // The description sits beside program's $ref in the Command's properties: draft-07 ignores it for validation, not for the help.
        Assert.Equal("The executable to run. Required; it must not be blank. On Windows, .cmd and .bat shims such as pnpm work.", help.Description);
    }

    [Fact]
    public void A_command_item_name_is_helped_with_the_description_beside_its_ref()
    {
        SchemaHelp name = ItemGuide("""{ "name": "a", "program": "x" }""").Help("/groups/0/items/0/name");

        Assert.Equal("The display name. Required; it must not be blank. Must be unique among its siblings (case-insensitive).", name.Description);
        Assert.Equal(new[] { "string" }, name.Types);
    }

    // The logvu schema: a column's Column-with-options branch has columnObject, whose path has a description beside its $ref.
    [Fact]
    public void A_logvu_column_path_is_helped_with_the_description_beside_its_ref()
    {
        const string logvuUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/logvu-config.schema.json";
        var resolver = new SchemaResolver([new EmbeddedSchemaSource()]);
        DocumentSchema loaded = DocumentSchema.Load(new SchemaChoice(new Uri(logvuUri), SchemaOrigin.File, null, null), resolver);
        SchemaGuide guide = loaded.Guide(ModelTestSupport.Parse("""{ "columns": [ { "path": "msg" } ] }""", Formats.FromName("json")!))
            ?? throw new InvalidOperationException("the logvu schema has no guide");

        Assert.Equal("A JSON path for JSON events, or a field name for text events. Required.", guide.Help("/columns/0/path").Description);
    }

    [Fact]
    public void A_group_item_has_the_items_array_help_and_program_is_not_allowed_in_it()
    {
        SchemaGuide guide = ItemGuide("""{ "name": "", "items": [] }""");

        // The Command branch is dropped: its additionalProperties is false and the value has items, which Command does not have.
        // The items schema of a group is type array or null.
        Assert.Equal(new[] { "array", "null" }, guide.Help("/groups/0/items/0/items").Types);
        Assert.False(guide.Help("/groups/0/items/0/items").NotAllowed);
        Assert.True(guide.Help("/groups/0/items/0/program").NotAllowed);
        Assert.Empty(guide.Help("/groups/0/items/0/program").Types);
    }

    [Fact]
    public void An_item_with_only_a_name_allows_program_because_the_Command_branch_allows_it()
    {
        // The item at index 1 has only a name, so no branch is dropped: both are kept. The Group branch forbids program, the Command allows it.
        SchemaGuide guide = Guide(ItemDocument.Replace("ITEM", """{ "name": "a", "program": "x" }, { "name": "" }"""));

        SchemaHelp program = guide.Help("/groups/0/items/1/program");
        Assert.False(program.NotAllowed);
        Assert.Equal(new[] { "string" }, program.Types);
    }
}
