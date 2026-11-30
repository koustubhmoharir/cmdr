using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// What the schema says about a place: the applicable schemas (through references, combinators, conditionals and the dialect keywords), the
/// suggestions in a container, and the skeleton of an add. Every expected value is written out by hand from the schema and the document.
/// </summary>
public sealed class SchemaGuideTests
{
    private const string RootUri = "http://cfgedit.invalid/schema.json";
    private const string Draft4 = "\"$schema\": \"http://json-schema.org/draft-04/schema#\", ";
    private const string Draft2020 = "\"$schema\": \"https://json-schema.org/draft/2020-12/schema\", ";

    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    // A cmdr-like settings schema: required and defaulted properties, enum descriptions, a deprecated property, a doNotSuggest property, and
    // groups whose items are a oneOf of a Command and a Group (titled).
    private const string CmdrSchema = """
        {
          "$schema": "http://json-schema.org/draft-07/schema#",
          "type": "object",
          "title": "Settings",
          "required": ["program"],
          "additionalProperties": false,
          "properties": {
            "program": { "type": "string", "minLength": 1, "description": "The program to run." },
            "port": { "type": "integer", "minimum": 1, "maximum": 65535, "default": 8080, "description": "The port to listen on." },
            "mode": {
              "type": "string",
              "enum": ["parallel", "sequence"],
              "enumDescriptions": ["Run the groups at once.", "Run the groups one by one."],
              "default": "parallel"
            },
            "old": { "type": "string", "deprecationMessage": "Use program instead." },
            "secret": { "type": "string", "doNotSuggest": true },
            "groups": {
              "type": "array",
              "items": {
                "type": "object",
                "required": ["name"],
                "properties": {
                  "name": { "type": "string" },
                  "items": { "type": "array", "items": { "$ref": "#/definitions/entry" } }
                }
              }
            }
          },
          "definitions": {
            "entry": {
              "oneOf": [
                {
                  "title": "Command",
                  "type": "object",
                  "required": ["run"],
                  "properties": {
                    "kind": { "const": "command" },
                    "run": { "type": "string", "description": "The command line." }
                  }
                },
                {
                  "title": "Group",
                  "type": "object",
                  "required": ["items"],
                  "properties": {
                    "kind": { "const": "group" },
                    "items": { "type": "array" }
                  }
                }
              ]
            }
          }
        }
        """;

    private const string CmdrDocument = """{"port": 1, "groups": [{"name": "g", "items": [{"kind": "command"}]}]}""";

    private static SchemaGuide Guide(string schema, string json, params (string Uri, string Text)[] remotes)
    {
        var documents = new Dictionary<string, string> { [RootUri] = schema };
        foreach ((string uri, string text) in remotes)
        {
            documents[uri] = text;
        }

        var resolver = new SchemaResolver([new MapSchemaSource(documents), new EmbeddedSchemaSource()]);
        DocumentSchema loaded = DocumentSchema.Load(new SchemaChoice(new Uri(RootUri), SchemaOrigin.File, null, null), resolver);
        return loaded.Guide(ModelTestSupport.Parse(json, StrictJson)) ?? throw new InvalidOperationException("the schema has no guide");
    }

    // The schema of a root keyword set, with a null instance: for the constraints, which do not depend on the value.
    private static SchemaHelp RootHelp(string keywords) => Guide("{" + keywords + "}", "null").Help(string.Empty);

    // A skeleton written as text, by hand-made rules: the kind and the text in parentheses, then the members in braces.
    // Object{server:Object{host:String(""),port:Number(8080)}} is an object with two members.
    private static string Dump(NewValue? value)
    {
        if (value is null)
        {
            return "null";
        }

        string text = value.Text is null ? string.Empty : "(" + value.Text + ")";
        string members = value.Members.Count == 0
            ? string.Empty
            : "{" + string.Join(",", value.Members.Select(member => member.Key + ":" + Dump(member.Value))) + "}";
        return value.Kind + text + members;
    }

    [Fact]
    public void A_settings_help_gives_the_title_kind_and_constraints_of_each_place()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        SchemaHelp root = guide.Help(string.Empty);
        Assert.Equal("Settings", root.Title);
        Assert.Equal(new[] { JsonValueKind.Object }, root.Kinds);
        Assert.Equal(new[] { "object" }, root.Types);
        Assert.False(root.Required);

        SchemaHelp program = guide.Help("/program");
        Assert.Equal("The program to run.", program.Description);
        Assert.Equal(new[] { JsonValueKind.String }, program.Kinds);
        Assert.Equal(new[] { "string" }, program.Types);
        Assert.Equal(new[] { "at least 1 character" }, program.Constraints);
        Assert.True(program.Required);

        SchemaHelp port = guide.Help("/port");
        Assert.Equal("The port to listen on.", port.Description);
        Assert.Equal(new[] { JsonValueKind.Number }, port.Kinds);
        Assert.Equal(new[] { "integer" }, port.Types);
        Assert.Equal(new[] { "1–65535" }, port.Constraints);
        Assert.Equal("8080", port.Default);
        Assert.False(port.Required);
    }

    [Fact]
    public void Allowed_values_carry_their_enum_descriptions_and_the_default_is_json()
    {
        SchemaHelp mode = Guide(CmdrSchema, CmdrDocument).Help("/mode");

        Assert.Equal(
            new[] { new AllowedValue("\"parallel\"", "Run the groups at once."), new AllowedValue("\"sequence\"", "Run the groups one by one.") },
            mode.Allowed);
        Assert.Equal("\"parallel\"", mode.Default);
        Assert.Equal(new[] { "string" }, mode.Types);
    }

    [Fact]
    public void A_deprecated_property_gives_its_message_and_a_doNotSuggest_property_still_has_help()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        Assert.Equal("Use program instead.", guide.Help("/old").Deprecated);
        Assert.Null(guide.Help("/program").Deprecated);
        SchemaHelp secret = guide.Help("/secret");
        Assert.Null(secret.Description);
        Assert.Equal(new[] { "string" }, secret.Types);
    }

    [Fact]
    public void Children_of_the_root_list_required_first_then_the_schema_order_and_deprecated_last_and_leave_out_present_and_doNotSuggest_names()
    {
        ChildSuggestions children = Guide(CmdrSchema, CmdrDocument).Children(string.Empty);

        Assert.Equal(new[] { "program", "mode", "old" }, children.Suggestions.Select(suggestion => suggestion.Name));
        Assert.True(children.Suggestions[0].Required);
        Assert.False(children.Suggestions[1].Required);
        Assert.Equal("Run the groups at once.", children.Suggestions[1].Help.Allowed[0].Description);
        Assert.Equal("Use program instead.", children.Suggestions[2].Help.Deprecated);
        Assert.Equal(new[] { "program" }, children.MissingRequired);
        Assert.False(children.OtherNames);
        Assert.Null(children.Item);
        Assert.Empty(children.Variants);
    }

    [Fact]
    public void A_required_name_the_object_lacks_is_missing_and_a_name_it_has_is_not_suggested()
    {
        ChildSuggestions children = Guide(CmdrSchema, """{"program": "p", "groups": []}""").Children(string.Empty);

        Assert.DoesNotContain("program", children.Suggestions.Select(suggestion => suggestion.Name));
        Assert.DoesNotContain("groups", children.Suggestions.Select(suggestion => suggestion.Name));
        Assert.Empty(children.MissingRequired);
    }

    [Fact]
    public void A_property_with_a_doNotSuggest_flag_is_never_suggested()
    {
        ChildSuggestions children = Guide(CmdrSchema, "{}").Children(string.Empty);

        Assert.DoesNotContain("secret", children.Suggestions.Select(suggestion => suggestion.Name));
        Assert.Equal(new[] { "program" }, children.MissingRequired);
    }

    [Theory]
    [InlineData("{\"additionalProperties\": false}", false)]
    [InlineData("{\"additionalProperties\": false, \"patternProperties\": {\"^x-\": {}}}", true)]
    [InlineData("{\"type\": \"object\"}", true)]
    [InlineData("{\"additionalProperties\": {\"type\": \"string\"}}", true)]
    [InlineData("{\"patternProperties\": {\"^x-\": {}}}", true)]
    public void Other_names_are_allowed_unless_a_schema_closes_the_object_and_no_pattern_admits_names(string schema, bool expected)
    {
        Assert.Equal(expected, Guide(schema, "{}").Children(string.Empty).OtherNames);
    }

    [Fact]
    public void Unevaluated_properties_false_closes_a_2020_12_object()
    {
        string schema = "{" + Draft2020 + "\"type\": \"object\", \"unevaluatedProperties\": false}";

        Assert.False(Guide(schema, "{}").Children(string.Empty).OtherNames);
    }

    [Fact]
    public void Children_of_an_item_that_is_command_shaped_suggest_only_the_command_branch()
    {
        ChildSuggestions children = Guide(CmdrSchema, CmdrDocument).Children("/groups/0/items/0");

        Assert.Equal(new[] { "run" }, children.Suggestions.Select(suggestion => suggestion.Name));
        Assert.True(children.Suggestions[0].Required);
        Assert.Equal("The command line.", children.Suggestions[0].Help.Description);
    }

    [Fact]
    public void An_item_that_is_command_shaped_is_helped_as_the_command_and_is_not_the_group()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        SchemaHelp item = guide.Help("/groups/0/items/0");
        Assert.Equal("Command", item.Title);
        Assert.Equal(new[] { "object" }, item.Types);
        Assert.Equal("The command line.", guide.Help("/groups/0/items/0/run").Description);

        // The Group branch is dropped, so its items member does not apply and its kind of "group" is not allowed.
        Assert.Empty(guide.Help("/groups/0/items/0/items").Types);
        Assert.Equal(new[] { "\"command\"" }, guide.Help("/groups/0/items/0/kind").Allowed.Select(allowed => allowed.Json));
    }

    [Fact]
    public void An_array_with_a_oneOf_item_gives_the_new_item_and_one_variant_per_branch_with_its_title_and_required_names()
    {
        ChildSuggestions children = Guide(CmdrSchema, CmdrDocument).Children("/groups/0/items");

        Assert.Empty(children.Suggestions);
        Assert.NotNull(children.Item);
        Assert.Equal(new[] { "object" }, children.Item!.Types);
        Assert.Equal(new[] { "Command", "Group" }, children.Variants.Select(variant => variant.Title));
        Assert.Equal(new[] { "run" }, children.Variants[0].Required);
        Assert.Equal(new[] { "items" }, children.Variants[1].Required);
        Assert.Equal(new[] { "object" }, children.Variants[1].Help.Types);
    }

    // A root that lists $schema among its properties, as the cmdr and logvu schemas do.
    private const string SchemaKeyProperties = """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "$schema": { "type": "string" },
            "name": { "type": "string" }
          }
        }
        """;

    [Fact]
    public void A_root_schema_key_the_file_has_is_not_suggested()
    {
        ChildSuggestions children = Guide(SchemaKeyProperties, """{"$schema": "https://example.test/app.json"}""").Children(string.Empty);

        Assert.Equal(new[] { "name" }, children.Suggestions.Select(suggestion => suggestion.Name));
    }

    [Fact]
    public void A_root_schema_key_the_file_lacks_is_suggested()
    {
        ChildSuggestions children = Guide(SchemaKeyProperties, "{}").Children(string.Empty);

        Assert.Equal(new[] { "$schema", "name" }, children.Suggestions.Select(suggestion => suggestion.Name));
    }

    [Fact]
    public void A_required_root_schema_key_the_file_has_is_not_missing()
    {
        const string schema = """{"type": "object", "required": ["$schema"], "properties": {"$schema": {"type": "string"}}}""";

        Assert.Empty(Guide(schema, """{"$schema": "https://example.test/app.json"}""").Children(string.Empty).MissingRequired);
        Assert.Equal(new[] { "$schema" }, Guide(schema, "{}").Children(string.Empty).MissingRequired);
    }

    // The item of a list is an enclosing schema with a description, and a oneOf whose branches have their own title and description.
    private const string BranchTextSchema = """
        {
          "type": "object",
          "properties": {
            "list": {
              "type": "array",
              "items": {
                "description": "An entry of a list.",
                "oneOf": [
                  { "title": "Command", "description": "Runs a program.", "type": "object", "required": ["run"], "properties": { "run": { "type": "string" } } },
                  { "title": "Group", "markdownDescription": "Holds **items**.", "type": "object", "required": ["items"], "properties": { "items": { "type": "array" } } }
                ]
              }
            }
          }
        }
        """;

    [Fact]
    public void A_variant_has_the_description_and_title_of_its_own_branch_and_the_item_keeps_the_enclosing_one()
    {
        ChildSuggestions children = Guide(BranchTextSchema, """{"list": []}""").Children("/list");

        Assert.Equal("An entry of a list.", children.Item!.Description);
        Assert.Equal("Runs a program.", children.Variants[0].Help.Description);
        Assert.Equal("Command", children.Variants[0].Help.Title);
        Assert.Equal("Holds items.", children.Variants[1].Help.Description);
        Assert.Equal("Group", children.Variants[1].Help.Title);
    }

    [Fact]
    public void An_object_inside_an_array_lists_only_its_own_missing_names()
    {
        ChildSuggestions children = Guide(CmdrSchema, CmdrDocument).Children("/groups/0");

        Assert.Empty(children.Suggestions);
        Assert.Empty(children.MissingRequired);
    }

    [Fact]
    public void A_name_that_does_not_exist_yet_is_helped_with_its_parents_required_list()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        Assert.True(guide.Help("/groups/0/name").Required);
        Assert.Equal(new[] { JsonValueKind.String }, guide.Help("/groups/0/name").Kinds);
        Assert.Equal(new[] { "object" }, guide.Help("/groups/0/items/3").Types);
    }

    [Fact]
    public void A_name_no_schema_allows_is_not_allowed_when_additionalProperties_is_false()
    {
        SchemaHelp help = Guide(CmdrSchema, CmdrDocument).Help("/nonexistent");

        Assert.True(help.NotAllowed);
        Assert.Empty(help.Kinds);
        Assert.Null(help.Description);
    }

    [Fact]
    public void Children_of_a_scalar_or_a_place_that_does_not_exist_are_empty()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        Assert.Empty(guide.Children("/groups/0/name").Suggestions);
        Assert.Null(guide.Children("/groups/0/name").Item);
        Assert.Empty(guide.Children("/nonexistent").Suggestions);
        Assert.Empty(guide.Children("/nonexistent").MissingRequired);
    }

    [Fact]
    public void A_pointer_that_is_not_valid_gives_empty_help_and_no_suggestions()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        Assert.Null(guide.Help("program").Description);
        Assert.Equal(7, guide.Help("program").Kinds.Count);
        Assert.Empty(guide.Children("program").Suggestions);
    }

    [Fact]
    public void Pointer_escapes_name_the_keys_with_slash_and_tilde()
    {
        const string schema = """
            { "properties": {
                "a/b": { "description": "Slash key.", "type": "string" },
                "c~d": { "description": "Tilde key.", "type": "string" } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("Slash key.", guide.Help("/a~1b").Description);
        Assert.Equal("Tilde key.", guide.Help("/c~0d").Description);
    }

    [Fact]
    public void A_draft_07_reference_ignores_its_siblings_for_validation_but_their_annotations_describe_it_and_a_2019_reference_keeps_them()
    {
        const string draft7 = """
            { "$schema": "http://json-schema.org/draft-07/schema#", "type": "object",
              "properties": { "ref": { "$ref": "#/definitions/t", "description": "Sibling ignored." } },
              "definitions": { "t": { "description": "Target.", "type": "integer" } } }
            """;
        const string draft2019 = """
            { "$schema": "https://json-schema.org/draft/2019-09/schema", "type": "object",
              "properties": { "ref": { "$ref": "#/definitions/t", "description": "Sibling kept." } },
              "definitions": { "t": { "description": "Target.", "type": "integer" } } }
            """;

        // The sibling's description is an annotation: it overrides the target's for the help, while its type and the target's stay validation only.
        SchemaHelp legacy = Guide(draft7, "{}").Help("/ref");
        Assert.Equal("Sibling ignored.", legacy.Description);
        Assert.Equal(new[] { "integer" }, legacy.Types);

        SchemaHelp modern = Guide(draft2019, "{}").Help("/ref");
        Assert.Equal("Sibling kept.", modern.Description);
        Assert.Equal(new[] { "integer" }, modern.Types);
    }

    [Fact]
    public void A_2020_12_defs_reference_is_followed()
    {
        const string schema = """
            { "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "object",
              "properties": { "item": { "$ref": "#/$defs/t" } },
              "$defs": { "t": { "description": "From defs.", "type": "string" } } }
            """;

        Assert.Equal("From defs.", Guide(schema, "{}").Help("/item").Description);
    }

    [Fact]
    public void allOf_merges_its_branches_into_one_help()
    {
        const string schema = """{ "allOf": [ { "title": "T", "type": "string" }, { "description": "D", "minLength": 2 } ] }""";
        SchemaHelp help = Guide(schema, "\"ab\"").Help(string.Empty);

        Assert.Equal("T", help.Title);
        Assert.Equal("D", help.Description);
        Assert.Equal(new[] { "string" }, help.Types);
        Assert.Equal(new[] { "at least 2 characters" }, help.Constraints);
    }

    [Fact]
    public void if_then_else_chooses_the_branch_the_value_passes()
    {
        const string schema = """
            { "type": "object",
              "properties": { "kind": { "enum": ["a", "b"] } },
              "if": { "properties": { "kind": { "const": "a" } }, "required": ["kind"] },
              "then": { "properties": { "x": { "description": "Only for a.", "type": "integer" } } },
              "else": { "properties": { "x": { "description": "Only for others.", "type": "string" } } } }
            """;

        SchemaHelp forA = Guide(schema, """{"kind": "a"}""").Help("/x");
        Assert.Equal("Only for a.", forA.Description);
        Assert.Equal(new[] { "integer" }, forA.Types);

        SchemaHelp forB = Guide(schema, """{"kind": "b"}""").Help("/x");
        Assert.Equal("Only for others.", forB.Description);
        Assert.Equal(new[] { "string" }, forB.Types);
    }

    [Fact]
    public void dependentSchemas_apply_only_when_their_trigger_is_present_and_their_required_names_are_required()
    {
        const string schema = """
            { "$schema": "https://json-schema.org/draft/2019-09/schema", "type": "object",
              "properties": { "credit": { "type": "integer" } },
              "dependentSchemas": { "credit": { "properties": { "card": { "description": "Card number.", "type": "string" } }, "required": ["card"] } } }
            """;

        ChildSuggestions withCredit = Guide(schema, """{"credit": 1}""").Children(string.Empty);
        Assert.Equal(new[] { "card" }, withCredit.Suggestions.Select(suggestion => suggestion.Name));
        Assert.True(withCredit.Suggestions[0].Required);
        Assert.Equal(new[] { "card" }, withCredit.MissingRequired);
        Assert.Equal("Card number.", Guide(schema, """{"credit": 1}""").Help("/card").Description);

        Assert.DoesNotContain("card", Guide(schema, "{}").Children(string.Empty).Suggestions.Select(suggestion => suggestion.Name));
        Assert.Null(Guide(schema, "{}").Help("/card").Description);
    }

    [Fact]
    public void patternProperties_give_the_help_of_every_name_that_matches()
    {
        const string schema = """{ "type": "object", "patternProperties": { "^x-": { "description": "Extension.", "type": "string" } } }""";
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("Extension.", guide.Help("/x-foo").Description);
        Assert.Null(guide.Help("/other").Description);
    }

    [Fact]
    public void additionalProperties_as_a_schema_gives_the_help_of_the_names_the_properties_do_not_name()
    {
        const string schema = """
            { "properties": { "a": { "description": "A." } }, "additionalProperties": { "description": "Other.", "type": "integer" } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("A.", guide.Help("/a").Description);
        SchemaHelp other = guide.Help("/b");
        Assert.Equal("Other.", other.Description);
        Assert.Equal(new[] { "integer" }, other.Types);
    }

    [Fact]
    public void A_2020_12_tuple_is_prefixItems_then_items_for_the_rest()
    {
        const string schema = """
            { "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "array",
              "prefixItems": [ { "description": "First.", "type": "string" }, { "description": "Second.", "type": "integer" } ],
              "items": { "description": "Rest.", "type": "boolean" } }
            """;
        SchemaGuide guide = Guide(schema, "[]");

        Assert.Equal("First.", guide.Help("/0").Description);
        Assert.Equal(new[] { "string" }, guide.Help("/0").Types);
        Assert.Equal("Second.", guide.Help("/1").Description);
        Assert.Equal("Rest.", guide.Help("/2").Description);
        Assert.Equal(new[] { "boolean" }, guide.Help("/2").Types);
        Assert.Equal("Rest.", Guide(schema, """["a", 1]""").Children(string.Empty).Item!.Description);
    }

    [Fact]
    public void prefixItems_is_not_a_keyword_before_2020_12_so_items_applies_to_every_item()
    {
        const string schema = """
            { "$schema": "http://json-schema.org/draft-07/schema#", "type": "array",
              "prefixItems": [ { "description": "Ignored." } ],
              "items": { "description": "All items." } }
            """;

        Assert.Equal("All items.", Guide(schema, "[]").Help("/0").Description);
    }

    [Fact]
    public void Array_form_items_with_additionalItems_is_the_tuple_in_draft_07_and_2019_09()
    {
        const string draft7 = """
            { "$schema": "http://json-schema.org/draft-07/schema#", "type": "array",
              "items": [ { "description": "First." }, { "description": "Second." } ],
              "additionalItems": { "description": "Rest." } }
            """;
        const string draft2019 = """
            { "$schema": "https://json-schema.org/draft/2019-09/schema", "type": "array",
              "items": [ { "description": "First." }, { "description": "Second." } ],
              "additionalItems": { "description": "Rest." } }
            """;

        foreach (string schema in new[] { draft7, draft2019 })
        {
            SchemaGuide guide = Guide(schema, "[]");
            Assert.Equal("First.", guide.Help("/0").Description);
            Assert.Equal("Second.", guide.Help("/1").Description);
            Assert.Equal("Rest.", guide.Help("/2").Description);
        }
    }

    [Fact]
    public void Draft_04_array_form_with_additionalItems_false_does_not_allow_the_items_past_the_tuple()
    {
        const string schema = """
            { "$schema": "http://json-schema.org/draft-04/schema#", "type": "array",
              "items": [ { "description": "First." }, { "description": "Second." } ], "additionalItems": false }
            """;
        SchemaGuide guide = Guide(schema, "[]");

        Assert.Equal("Second.", guide.Help("/1").Description);
        Assert.True(guide.Help("/2").NotAllowed);
    }

    [Fact]
    public void dependencies_are_the_draft_07_form_and_dependentRequired_is_the_2019_09_form()
    {
        const string draft7 = """
            { "$schema": "http://json-schema.org/draft-07/schema#", "type": "object",
              "properties": { "a": {}, "b": { "description": "B." } }, "dependencies": { "a": ["b"] } }
            """;
        const string draft2019 = """
            { "$schema": "https://json-schema.org/draft/2019-09/schema", "type": "object",
              "properties": { "a": {}, "b": { "description": "B." } }, "dependentRequired": { "a": ["b"] } }
            """;
        const string draft2019WithDependencies = """
            { "$schema": "https://json-schema.org/draft/2019-09/schema", "type": "object",
              "properties": { "a": {}, "b": { "description": "B." } }, "dependencies": { "a": ["b"] } }
            """;

        Assert.True(Guide(draft7, """{"a": 1}""").Help("/b").Required);
        Assert.True(Guide(draft2019, """{"a": 1}""").Help("/b").Required);
        Assert.False(Guide(draft2019, "{}").Help("/b").Required);
        Assert.False(Guide(draft2019WithDependencies, """{"a": 1}""").Help("/b").Required);
    }

    [Fact]
    public void recursiveRef_in_2019_09_resolves_to_the_resource_and_dynamicRef_in_2020_12_to_the_anchor()
    {
        const string recursive = """
            { "$schema": "https://json-schema.org/draft/2019-09/schema", "$id": "https://example.test/tree.json", "$recursiveAnchor": true,
              "type": "object", "properties": { "name": { "description": "Node name.", "type": "string" }, "child": { "$recursiveRef": "#" } } }
            """;
        const string dynamic = """
            { "$schema": "https://json-schema.org/draft/2020-12/schema", "$id": "https://example.test/list.json", "$dynamicAnchor": "node",
              "type": "object", "properties": { "value": { "description": "Value.", "type": "string" }, "next": { "$dynamicRef": "#node" } } }
            """;

        Assert.Equal("Node name.", Guide(recursive, "{}").Help("/child/child/name").Description);
        Assert.Equal("Value.", Guide(dynamic, "{}").Help("/next/next/value").Description);
    }

    [Fact]
    public void Remote_references_are_followed_through_the_resolver()
    {
        const string schema = """{ "properties": { "port": { "$ref": "http://cfgedit.invalid/ports.json" } } }""";
        const string ports = """{ "description": "From a remote.", "type": "integer" }""";

        SchemaHelp help = Guide(schema, "{}", ("http://cfgedit.invalid/ports.json", ports)).Help("/port");

        Assert.Equal("From a remote.", help.Description);
    }

    [Fact]
    public void A_boolean_type_gives_both_boolean_kinds_and_integer_and_number_stay_apart()
    {
        SchemaGuide guide = Guide("""{ "properties": { "b": { "type": "boolean" }, "i": { "type": "integer" }, "n": { "type": "number" }, "u": { "type": ["integer", "string"] } } }""", "{}");

        Assert.Equal(new[] { JsonValueKind.True, JsonValueKind.False }, guide.Help("/b").Kinds);
        Assert.Equal(new[] { "boolean" }, guide.Help("/b").Types);
        Assert.Equal(new[] { "integer" }, guide.Help("/i").Types);
        Assert.Equal(new[] { "number" }, guide.Help("/n").Types);
        Assert.Equal(new[] { "integer", "string" }, guide.Help("/u").Types);
        Assert.Equal(new[] { JsonValueKind.Number, JsonValueKind.String }, guide.Help("/u").Kinds);
    }

    [Fact]
    public void An_enum_restricts_the_kinds_to_the_kinds_of_its_values()
    {
        SchemaGuide guide = Guide("""{ "properties": { "e": { "enum": [1, "a", true, null, {}, []] }, "x": { "type": "integer", "enum": [1.5, 2] }, "c": { "type": "string", "enum": [1] } } }""", "{}");

        Assert.Equal(new[] { "integer", "string", "boolean", "null", "object", "array" }, guide.Help("/e").Types);
        Assert.Equal(
            new[] { JsonValueKind.Number, JsonValueKind.String, JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null, JsonValueKind.Object, JsonValueKind.Array },
            guide.Help("/e").Kinds);
        Assert.Equal(new[] { "integer" }, guide.Help("/x").Types);
        Assert.Empty(guide.Help("/c").Kinds);
        Assert.Empty(guide.Help("/c").Types);
    }

    [Fact]
    public void A_place_nothing_restricts_allows_every_kind_and_a_place_the_schema_forbids_allows_none()
    {
        SchemaHelp any = Guide("{}", "{}").Help(string.Empty);
        Assert.Equal(7, any.Kinds.Count);
        Assert.Empty(any.Types);
        Assert.False(any.NotAllowed);

        SchemaHelp forbidden = Guide("false", "{}").Help(string.Empty);
        Assert.True(forbidden.NotAllowed);
        Assert.Empty(forbidden.Kinds);
    }

    [Fact]
    public void Deprecation_by_flag_in_2020_12_and_readOnly_are_reported()
    {
        const string schema = """
            { "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "object",
              "properties": { "old": { "deprecated": true }, "fixed": { "readOnly": true } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("deprecated", guide.Help("/old").Deprecated);
        Assert.True(guide.Help("/fixed").ReadOnly);
        Assert.False(guide.Help("/old").ReadOnly);
    }

    [Fact]
    public void markdownDescription_is_preferred_over_description_and_converted()
    {
        const string schema = """
            { "properties": {
                "both": { "description": "Plain.", "markdownDescription": "**Markdown** `code`." },
                "plain": { "description": "Plain only." } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("Markdown `code`.", guide.Help("/both").Description);
        Assert.Equal("Plain only.", guide.Help("/plain").Description);
    }

    [Theory]
    [MemberData(nameof(ConstraintRows))]
    public void Constraint_texts_have_their_exact_forms(string keywords, string[] expected)
    {
        Assert.Equal(expected, RootHelp(keywords).Constraints);
    }

    public static IEnumerable<object[]> ConstraintRows()
    {
        // Bounds: inclusive pairs as a range, otherwise each side on its own; exclusive sides as > and <.
        yield return ["\"minimum\": 0", new[] { "≥ 0" }];
        yield return ["\"maximum\": 5", new[] { "≤ 5" }];
        yield return ["\"minimum\": 1, \"maximum\": 65535", new[] { "1–65535" }];
        yield return ["\"exclusiveMinimum\": 0", new[] { "> 0" }];
        yield return ["\"exclusiveMaximum\": 1.5", new[] { "< 1.5" }];
        yield return ["\"exclusiveMinimum\": 0, \"exclusiveMaximum\": 10", new[] { "> 0", "< 10" }];
        yield return ["\"minimum\": 0, \"exclusiveMaximum\": 10", new[] { "≥ 0", "< 10" }];
        yield return ["\"minimum\": -1.5", new[] { "≥ -1.5" }];
        yield return ["\"minimum\": 1e25", new[] { "≥ 1e+25" }];
        yield return ["\"minimum\": 0.001", new[] { "≥ 0.001" }];
        yield return ["\"minimum\": 0, \"exclusiveMinimum\": 0", new[] { "> 0" }];
        yield return ["\"minimum\": 1, \"exclusiveMinimum\": 0", new[] { "≥ 1" }];

        // multipleOf.
        yield return ["\"multipleOf\": 0.5", new[] { "multiple of 0.5" }];

        // Lengths in characters.
        yield return ["\"minLength\": 3, \"maxLength\": 20", new[] { "3–20 characters" }];
        yield return ["\"minLength\": 1", new[] { "at least 1 character" }];
        yield return ["\"minLength\": 3", new[] { "at least 3 characters" }];
        yield return ["\"maxLength\": 1", new[] { "at most 1 character" }];
        yield return ["\"maxLength\": 20", new[] { "at most 20 characters" }];
        yield return ["\"minLength\": 2, \"maxLength\": 2", new[] { "exactly 2 characters" }];

        // Item and property counts.
        yield return ["\"minItems\": 1", new[] { "at least 1 item" }];
        yield return ["\"minItems\": 1, \"maxItems\": 5", new[] { "1–5 items" }];
        yield return ["\"maxItems\": 1", new[] { "at most 1 item" }];
        yield return ["\"minItems\": 2, \"maxItems\": 2", new[] { "exactly 2 items" }];
        yield return ["\"minProperties\": 2", new[] { "at least 2 properties" }];
        yield return ["\"maxProperties\": 3", new[] { "at most 3 properties" }];
        yield return ["\"minProperties\": 1, \"maxProperties\": 4", new[] { "1–4 properties" }];

        // Pattern, format and uniqueness.
        yield return ["\"pattern\": \"^[a-z]+$\"", new[] { "pattern ^[a-z]+$" }];
        yield return ["\"format\": \"date\"", new[] { "format date" }];
        yield return ["\"uniqueItems\": true", new[] { "unique items" }];
        yield return ["\"uniqueItems\": false", Array.Empty<string>()];
    }

    [Fact]
    public void A_pattern_shows_its_visible_characters_written_out_and_names_the_escapes_that_remain()
    {
        // The JSON text "^[^\\u0000]*$" is the pattern ^[^\u0000]*$, whose NUL shows as \0 and is the only escape left to name.
        SchemaHelp help = Guide("{ \"pattern\": \"^[^\\\\u0000]*$\\\\u0041\" }", "null").Help(string.Empty);

        Assert.Equal(new[] { @"pattern ^[^\0]*$A" }, help.Constraints);
        Assert.Equal(new[] { (Escape: @"\0", Name: "null") }, help.PatternEscapes);
    }

    [Fact]
    public void Draft_04_exclusive_minimum_is_a_flag_beside_minimum()
    {
        SchemaHelp help = Guide("{" + Draft4 + "\"minimum\": 1, \"exclusiveMinimum\": true, \"maximum\": 5}", "null").Help(string.Empty);

        Assert.Equal(new[] { "> 1", "≤ 5" }, help.Constraints);
    }

    [Fact]
    public void A_skeleton_of_a_scalar_is_its_default_else_the_empty_value_of_the_first_allowed_kind()
    {
        SchemaGuide guide = Guide(
            """
            { "properties": {
                "port": { "type": "integer", "default": 8080 },
                "name": { "type": "string" },
                "count": { "type": "integer" },
                "flag": { "type": "boolean" },
                "none": { "type": ["null", "string"] },
                "nul": { "type": "null" },
                "list": { "type": "array" },
                "any": {},
                "object": { "type": "object", "default": { "a": 1 } } } }
            """,
            "{}");

        Assert.Equal("Number(8080)", Dump(guide.Skeleton("/port", guide.Help("/port"))));
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/name", guide.Help("/name"))));
        Assert.Equal("Number(0)", Dump(guide.Skeleton("/count", guide.Help("/count"))));
        Assert.Equal("False(false)", Dump(guide.Skeleton("/flag", guide.Help("/flag"))));
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/none", guide.Help("/none"))));
        Assert.Equal("Null(null)", Dump(guide.Skeleton("/nul", guide.Help("/nul"))));
        Assert.Equal("Array", Dump(guide.Skeleton("/list", guide.Help("/list"))));
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/any", guide.Help("/any"))));
        Assert.Equal("Object{a:Number(1)}", Dump(guide.Skeleton("/object", guide.Help("/object"))));
    }

    [Fact]
    public void A_skeleton_of_an_object_adds_its_required_members_each_as_a_skeleton_of_its_own()
    {
        const string schema = """
            { "type": "object", "required": ["server"], "properties": {
                "server": { "type": "object", "required": ["host", "port"], "properties": {
                    "host": { "type": "string" }, "port": { "type": "integer", "default": 8080 } } } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal(
            "Object{server:Object{host:String(\"\"),port:Number(8080)}}",
            Dump(guide.Skeleton(string.Empty, guide.Help(string.Empty))));
    }

    [Fact]
    public void A_recursive_schema_stops_the_skeleton_at_its_first_repeat()
    {
        const string schema = """{ "type": "object", "required": ["child"], "properties": { "child": { "$ref": "#" } } }""";
        SchemaGuide guide = Guide(schema, "{}");

        NewValue root = guide.Skeleton(string.Empty, guide.Help(string.Empty))!;

        Assert.Equal(new[] { "child" }, root.Members.Select(member => member.Key));
        Assert.Equal(JsonValueKind.Object, root.Members[0].Value.Kind);
        Assert.Empty(root.Members[0].Value.Members);
    }

    [Fact]
    public void A_skeleton_stops_adding_required_members_four_levels_down()
    {
        const string schema = """
            { "type": "object", "required": ["a"], "properties": {
                "a": { "type": "object", "required": ["b"], "properties": {
                  "b": { "type": "object", "required": ["c"], "properties": {
                    "c": { "type": "object", "required": ["d"], "properties": {
                      "d": { "type": "object", "required": ["e"], "properties": {
                        "e": { "type": "string" } } } } } } } } } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        NewValue root = guide.Skeleton(string.Empty, guide.Help(string.Empty))!;

        NewValue a = root.Members[0].Value;
        NewValue b = a.Members[0].Value;
        NewValue c = b.Members[0].Value;
        Assert.Equal("c", b.Members[0].Key);
        Assert.Equal("d", c.Members[0].Key);
        NewValue d = c.Members[0].Value;
        Assert.Equal(JsonValueKind.Object, d.Kind);
        Assert.Empty(d.Members);
    }

    [Fact]
    public void A_skeleton_of_a_chosen_variant_adds_only_that_variants_required_members()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);
        ArrayVariant group = guide.Children("/groups/0/items").Variants[1];

        NewValue skeleton = guide.Skeleton("/groups/0/items/1", group.Help)!;

        Assert.Equal("Object{items:Array}", Dump(skeleton));
    }

    [Fact]
    public void A_skeleton_puts_a_required_member_in_the_order_its_schema_declares_it_not_the_order_of_the_required_lists()
    {
        // The first schema of the allOf requires port, and the second requires host and declares host before port. The skeleton follows the
        // declaration, so host comes first, although the required lists meet port first.
        const string schema = """
            { "type": "object", "required": ["server"], "properties": {
                "server": { "allOf": [
                  { "required": ["port"] },
                  { "type": "object", "required": ["host"], "properties": {
                      "host": { "type": "string" }, "port": { "type": "integer", "default": 8080 } } } ] } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        NewValue root = guide.Skeleton(string.Empty, guide.Help(string.Empty))!;

        Assert.Equal("Object{server:Object{host:String(\"\"),port:Number(8080)}}", Dump(root));
    }

    [Fact]
    public void A_skeleton_of_a_place_nothing_is_allowed_at_is_null()
    {
        SchemaGuide guide = Guide(CmdrSchema, CmdrDocument);

        Assert.Null(guide.Skeleton("/nonexistent", guide.Help("/nonexistent")));
        Assert.Null(guide.Skeleton("program", SchemaHelp.Empty));
    }

    [Fact]
    public void A_schema_that_reaches_its_budget_gives_empty_answers_and_does_not_throw()
    {
        // The branch refers back to the whole schema on the same value, which the evaluator reports as a recursion limit.
        const string schema = """{ "anyOf": [ { "$ref": "#" }, { "type": "string" } ] }""";
        SchemaGuide guide = Guide(schema, "{}");

        SchemaHelp help = guide.Help(string.Empty);
        Assert.Null(help.Title);
        Assert.Equal(7, help.Kinds.Count);
        Assert.Empty(guide.Children(string.Empty).Suggestions);
        Assert.Null(guide.Skeleton(string.Empty, help));
    }

    [Fact]
    public void A_oneOf_of_string_and_object_items_allows_both_kinds_and_a_skeleton_is_the_first_branch()
    {
        const string schema = """
            { "type": "object", "properties": { "items": { "type": "array", "items": { "oneOf": [ { "type": "string" }, { "type": "object" } ] } } } }
            """;
        SchemaGuide guide = Guide(schema, """{"items": []}""");

        SchemaHelp item = guide.Help("/items/0");
        Assert.Equal(new[] { JsonValueKind.String, JsonValueKind.Object }, item.Kinds);
        Assert.Equal(new[] { "string", "object" }, item.Types);
        Assert.Equal(new[] { JsonValueKind.String, JsonValueKind.Object }, guide.Children("/items").Item!.Kinds);
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/items/0", item)));
    }

    [Fact]
    public void A_skeleton_takes_the_first_branch_of_a_union_in_its_listed_order()
    {
        const string schema = """
            { "type": "object", "properties": {
                "objectFirst": { "oneOf": [ { "type": "object" }, { "type": "string" } ] },
                "nullFirst": { "anyOf": [ { "type": "null" }, { "type": "integer" } ] } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("Object", Dump(guide.Skeleton("/objectFirst", guide.Help("/objectFirst"))));
        Assert.Equal("Number(0)", Dump(guide.Skeleton("/nullFirst", guide.Help("/nullFirst"))));
    }

    [Fact]
    public void An_absent_place_under_if_then_else_allows_the_union_of_then_and_else()
    {
        const string schema = """
            { "type": "object", "properties": { "p": {
                "if": { "properties": { "k": { "const": "a" } } },
                "then": { "type": "string" },
                "else": { "type": "integer" } } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        SchemaHelp absent = guide.Help("/p");
        Assert.Equal(new[] { JsonValueKind.String, JsonValueKind.Number }, absent.Kinds);
        Assert.Equal(new[] { "string", "integer" }, absent.Types);
    }

    [Fact]
    public void An_absent_place_under_if_with_only_then_is_not_restricted_because_the_missing_else_allows_anything()
    {
        const string schema = """
            { "type": "object", "properties": { "p": {
                "if": { "properties": { "k": { "const": "a" } } },
                "then": { "type": "string" } } } }
            """;

        Assert.Equal(7, Guide(schema, "{}").Help("/p").Kinds.Count);
    }

    [Fact]
    public void A_member_matched_by_properties_and_by_a_pattern_has_both_schemas_and_additionalProperties_does_not_apply()
    {
        const string schema = """
            { "type": "object",
              "properties": { "a": { "description": "Property.", "type": "string" } },
              "patternProperties": { "^a": { "minLength": 2 } },
              "additionalProperties": { "description": "Other." } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        SchemaHelp a = guide.Help("/a");
        Assert.Equal("Property.", a.Description);
        Assert.Equal(new[] { "string" }, a.Types);
        Assert.Equal(new[] { "at least 2 characters" }, a.Constraints);

        // Only the pattern matches "ab": additionalProperties does not apply, so there is no description.
        SchemaHelp ab = guide.Help("/ab");
        Assert.Null(ab.Description);
        Assert.Equal(new[] { "at least 2 characters" }, ab.Constraints);

        // Nothing but additionalProperties applies to "b".
        Assert.Equal("Other.", guide.Help("/b").Description);
    }

    [Fact]
    public void A_skeleton_takes_the_first_const_or_enum_value_when_there_is_no_default()
    {
        const string schema = """
            { "type": "object", "properties": {
                "mode": { "type": "string", "enum": ["x", "y"] },
                "fixed": { "const": 5 },
                "obj": { "enum": [ { "a": 1 } ] },
                "withDefault": { "enum": ["x", "y"], "default": "y" } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("String(\"x\")", Dump(guide.Skeleton("/mode", guide.Help("/mode"))));
        Assert.Equal("Number(5)", Dump(guide.Skeleton("/fixed", guide.Help("/fixed"))));
        Assert.Equal("Object{a:Number(1)}", Dump(guide.Skeleton("/obj", guide.Help("/obj"))));
        Assert.Equal("String(\"y\")", Dump(guide.Skeleton("/withDefault", guide.Help("/withDefault"))));
    }

    [Fact]
    public void Without_a_type_the_skeleton_takes_the_family_its_keywords_point_at_and_the_kinds_stay_all()
    {
        const string schema = """
            { "properties": {
                "obj": { "properties": { "a": { "type": "string" } }, "required": ["a"] },
                "objOnly": { "minProperties": 1 },
                "arr": { "items": {} },
                "arrWithObjectKeyword": { "items": {}, "minProperties": 1 },
                "str": { "minLength": 2 },
                "strWithNumber": { "minLength": 2, "minimum": 5 },
                "num": { "multipleOf": 3 },
                "numWithArray": { "maximum": 9, "uniqueItems": true },
                "any": {} } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal("Object{a:String(\"\")}", Dump(guide.Skeleton("/obj", guide.Help("/obj"))));
        Assert.Equal("Object", Dump(guide.Skeleton("/objOnly", guide.Help("/objOnly"))));
        Assert.Equal("Array", Dump(guide.Skeleton("/arr", guide.Help("/arr"))));
        Assert.Equal("Object", Dump(guide.Skeleton("/arrWithObjectKeyword", guide.Help("/arrWithObjectKeyword"))));
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/str", guide.Help("/str"))));
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/strWithNumber", guide.Help("/strWithNumber"))));
        Assert.Equal("Number(0)", Dump(guide.Skeleton("/num", guide.Help("/num"))));
        Assert.Equal("Array", Dump(guide.Skeleton("/numWithArray", guide.Help("/numWithArray"))));
        Assert.Equal("String(\"\")", Dump(guide.Skeleton("/any", guide.Help("/any"))));
        Assert.Equal(7, guide.Help("/obj").Kinds.Count);
    }

    [Fact]
    public void An_object_default_is_a_container_with_its_members_and_an_array_default_a_container_with_its_items()
    {
        const string schema = """
            { "type": "object", "properties": {
                "server": { "type": "object", "default": { "host": "a", "port": 8080, "tags": ["x", 1], "on": true } },
                "list": { "type": "array", "default": [ { "name": "n" }, null ] },
                "mode": { "enum": [ { "a": 1 } ] },
                "dup": { "type": "object", "default": { "k": 1, "k": 2 } } } }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        Assert.Equal(
            "Object{host:String(\"a\"),port:Number(8080),tags:Array{:String(\"x\"),:Number(1)},on:True(true)}",
            Dump(guide.Skeleton("/server", guide.Help("/server"))));
        Assert.Equal("Array{:Object{name:String(\"n\")},:Null(null)}", Dump(guide.Skeleton("/list", guide.Help("/list"))));
        Assert.Equal("Object{a:Number(1)}", Dump(guide.Skeleton("/mode", guide.Help("/mode"))));
        Assert.Equal("Object{k:Number(2)}", Dump(guide.Skeleton("/dup", guide.Help("/dup"))));
    }

    [Fact]
    public void A_document_with_no_ready_schema_or_no_instance_view_has_no_guide()
    {
        var resolver = new SchemaResolver([new MapSchemaSource(new Dictionary<string, string>()), new EmbeddedSchemaSource()]);
        DocumentSchema none = DocumentSchema.Load(new SchemaChoice(null, SchemaOrigin.None, null, null), resolver);
        Assert.Null(none.Guide(ModelTestSupport.Parse("{}", StrictJson)));

        DocumentSchema ready = DocumentSchema.Load(new SchemaChoice(new Uri(RootUri), SchemaOrigin.File, null, null), new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [RootUri] = "{}" }), new EmbeddedSchemaSource()]));
        Assert.Null(ready.Guide(ModelTestSupport.Parse("A=1", Formats.FromName("env")!)));
    }

    [Fact]
    public void A_yaml_second_document_is_helped_through_its_own_root()
    {
        const string schemaText = "{\"type\": \"object\", \"properties\": {\"b\": {\"type\": \"string\", \"description\": \"Bee\"}}}";
        DocumentSchema schema = DocumentSchema.Load(
            new SchemaChoice(new Uri(RootUri), SchemaOrigin.File, null, null),
            new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [RootUri] = schemaText }), new EmbeddedSchemaSource()]));
        ConfigDocument document = ModelTestSupport.Parse("---\na: 1\n---\nb: 2\n", EditTestSupport.Yaml);

        var found = schema.GuideFor(document, new NodePath([new ItemStep(1), new ItemStep(0), new MemberStep("b", 0)]));

        Assert.NotNull(found);
        SchemaHelp help = found.Value.Guide.Help("/b");
        Assert.Equal("Bee", help.Description);
        Assert.Equal(new[] { "string" }, help.Types);
    }

    [Fact]
    public void A_toml_table_suggests_its_missing_members_with_pointers_below_the_root_table()
    {
        const string schemaText = """
            {
              "type": "object",
              "properties": {
                "server": {
                  "type": "object",
                  "properties": { "port": { "type": "integer" }, "host": { "type": "string" } }
                }
              }
            }
            """;
        DocumentSchema schema = DocumentSchema.Load(
            new SchemaChoice(new Uri(RootUri), SchemaOrigin.File, null, null),
            new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [RootUri] = schemaText }), new EmbeddedSchemaSource()]));
        ConfigDocument document = ModelTestSupport.Parse("[server]\nport = 1\n", EditTestSupport.Toml);

        var found = schema.GuideFor(document, new NodePath([new ItemStep(0), new MemberStep("server", 0)]));

        Assert.NotNull(found);
        Assert.Equal(new NodePath([new ItemStep(0)]), found.Value.RootPath);
        ChildSuggestions children = found.Value.Guide.Children("/server");
        Assert.Equal(new[] { "host" }, children.Suggestions.Select(suggestion => suggestion.Name));
    }

    [Fact]
    public void A_draft_07_ref_sibling_description_overrides_the_referenced_description_for_the_help()
    {
        const string schema = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "type": "object",
              "properties": { "p": { "$ref": "#/definitions/t", "description": "Sibling." } },
              "definitions": { "t": { "type": "string", "description": "Target." } }
            }
            """;
        SchemaHelp help = Guide(schema, """{"p": "x"}""").Help("/p");

        Assert.Equal("Sibling.", help.Description);
        Assert.Equal(new[] { "string" }, help.Types);
    }

    [Fact]
    public void A_place_s_own_description_wins_over_a_draft_07_ref_sibling_met_later_in_its_allOf()
    {
        const string schema = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "type": "object",
              "properties": {
                "p": { "description": "Outer.", "allOf": [ { "$ref": "#/definitions/t", "description": "Inner sibling." } ] }
              },
              "definitions": { "t": { "type": "string", "description": "Target." } }
            }
            """;
        SchemaHelp help = Guide(schema, """{"p": "x"}""").Help("/p");

        Assert.Equal("Outer.", help.Description);
        Assert.Equal(new[] { "string" }, help.Types);
    }

    [Fact]
    public void A_draft_07_ref_sibling_type_does_not_change_the_kinds_of_the_referenced_schema()
    {
        const string schema = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "type": "object",
              "properties": { "p": { "$ref": "#/definitions/t", "type": "string" } },
              "definitions": { "t": { "type": "integer" } }
            }
            """;
        SchemaHelp help = Guide(schema, """{"p": 1}""").Help("/p");

        Assert.Equal(new[] { "integer" }, help.Types);
        Assert.False(help.NotAllowed);
    }

    [Fact]
    public void A_2019_09_ref_sibling_type_still_applies_beside_its_ref()
    {
        // From 2019-09 the siblings of $ref apply: the string and the integer restrictions meet in nothing.
        const string schema = """
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "type": "object",
              "properties": { "p": { "$ref": "#/$defs/t", "type": "string" } },
              "$defs": { "t": { "type": "integer" } }
            }
            """;
        SchemaHelp help = Guide(schema, """{"p": 1}""").Help("/p");

        Assert.Empty(help.Types);
    }

    [Fact]
    public void A_branch_whose_not_the_value_meets_at_the_value_itself_is_dropped()
    {
        // The value has a, which the second branch's not forbids: that branch is the wrong one, so its false property a does not apply.
        const string schema = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "type": "object",
              "oneOf": [
                { "title": "Has a", "required": [ "a" ], "properties": { "a": { "type": "string", "description": "A text." } } },
                { "title": "Not a", "not": { "required": [ "a" ] }, "properties": { "a": false } }
              ]
            }
            """;
        SchemaHelp help = Guide(schema, """{"a": "x"}""").Help("/a");

        Assert.False(help.NotAllowed);
        Assert.Equal(new[] { "string" }, help.Types);
        Assert.Equal("A text.", help.Description);
    }

    [Fact]
    public void A_branch_that_forbids_a_member_the_value_has_by_additionalProperties_false_is_dropped()
    {
        const string schema = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "oneOf": [
                { "title": "Plain", "properties": { "a": { "type": "string", "description": "A text." } }, "additionalProperties": false },
                { "title": "Other", "required": [ "b" ], "properties": { "b": { "type": "string" } }, "additionalProperties": false }
              ]
            }
            """;
        SchemaGuide guide = Guide(schema, """{"a": "x"}""");

        // Other is dropped: the value has a, which Other does not name and so forbids. Only Plain applies, and it forbids b.
        SchemaHelp a = guide.Help("/a");
        Assert.False(a.NotAllowed);
        Assert.Equal(new[] { "string" }, a.Types);
        Assert.Equal("A text.", a.Description);
        Assert.True(guide.Help("/b").NotAllowed);
    }

    [Fact]
    public void A_member_one_alternative_allows_is_allowed_even_when_another_alternative_forbids_it()
    {
        // Both branches are kept: the value {} contradicts neither. Closed allows c; Open forbids it (additionalProperties false).
        const string schema = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "type": "object",
              "oneOf": [
                { "title": "Closed", "required": [ "c" ], "properties": { "c": { "type": "string", "description": "A C." } }, "additionalProperties": false },
                { "title": "Open", "required": [ "o" ], "properties": { "o": { "type": "string" } }, "additionalProperties": false }
              ]
            }
            """;
        SchemaGuide guide = Guide(schema, "{}");

        SchemaHelp c = guide.Help("/c");
        Assert.False(c.NotAllowed);
        Assert.Equal(new[] { "string" }, c.Types);
        Assert.Equal("A C.", c.Description);

        // No branch allows x, so it is not allowed.
        Assert.True(guide.Help("/x").NotAllowed);
    }
}
