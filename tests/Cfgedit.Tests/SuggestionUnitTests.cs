using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The pure parts of the schema lists and inserts: the JSON pointer of a node, the type menu's order, the rows of the property and variant
/// lists, the skeleton edit (its text, its node, and one undo step), and the limit of the Add kinds to a schema's kinds. No terminal.
/// </summary>
public sealed class SuggestionUnitTests : IDisposable
{
    private static readonly Cfgedit.Core.Model.IConfigFormat Json = Formats.FromName("json")!;
    private static readonly NodePath RootValue = NodePath.Empty.Append(new ItemStep(0));

    private readonly string _folder = Directory.CreateTempSubdirectory("cfgedit-tests-suggest-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    // ----- JSON pointers -----

    [Fact]
    public void The_root_value_is_the_empty_pointer()
    {
        Assert.Equal(string.Empty, SchemaPointers.Of(RootValue));
    }

    [Fact]
    public void Members_and_items_are_reference_tokens_with_keys_escaped()
    {
        NodePath path = RootValue
            .Append(new MemberStep("servers", 0))
            .Append(new ItemStep(1))
            .Append(new MemberStep("a/b", 0))
            .Append(new MemberStep("m~n", 0));

        Assert.Equal("/servers/1/a~1b/m~0n", SchemaPointers.Of(path));
    }

    [Fact]
    public void The_document_node_a_comment_an_xml_step_and_a_path_not_at_the_root_have_no_pointer()
    {
        Assert.Null(SchemaPointers.Of(NodePath.Empty));
        Assert.Null(SchemaPointers.Of(RootValue.Append(new MemberStep("a", 0)).Append(new CommentStep(0))));
        Assert.Null(SchemaPointers.Of(NodePath.Empty.Append(new ElementStep("root", 0))));
        Assert.Null(SchemaPointers.Of(NodePath.Empty.Append(new ItemStep(1)).Append(new MemberStep("a", 0))));
    }

    // ----- Type menu order -----

    [Fact]
    public void The_type_menu_lists_the_allowed_kinds_first_then_a_separator_then_the_others()
    {
        IReadOnlyList<JsonValueKind> usual = [JsonValueKind.String, JsonValueKind.Number, JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null, JsonValueKind.Object, JsonValueKind.Array];

        IReadOnlyList<JsonValueKind?> rows = TypeMenu.Order(usual, [JsonValueKind.Object, JsonValueKind.String]);

        Assert.Equal(
            [JsonValueKind.String, JsonValueKind.Object, null, JsonValueKind.Number, JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null, JsonValueKind.Array],
            rows);
    }

    [Fact]
    public void Without_a_schema_or_with_every_kind_allowed_the_menu_has_no_separator()
    {
        IReadOnlyList<JsonValueKind> usual = [JsonValueKind.String, JsonValueKind.Number, JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null, JsonValueKind.Object, JsonValueKind.Array];

        Assert.Equal(usual.Select(kind => (JsonValueKind?)kind), TypeMenu.Order(usual, usual));
        Assert.Equal(usual.Select(kind => (JsonValueKind?)kind), TypeMenu.Order(usual, []));
    }

    // ----- Rows of the lists -----

    [Fact]
    public void A_property_row_is_the_name_and_the_required_mark_and_its_help_is_for_the_pane_and_the_other_names_row_is_extra_and_last()
    {
        var nameHelp = new SchemaHelp { Description = "The name." };
        var portHelp = new SchemaHelp { Description = "Port\n  of  the\nserver" };
        var oldHelp = new SchemaHelp { Description = "x", Deprecated = "use name" };
        var suggestions = new ChildSuggestions(
            [
                new Suggestion("name", nameHelp, Required: false),
                new Suggestion("port", portHelp, Required: true),
                new Suggestion("old", oldHelp, Required: false),
            ],
            [],
            OtherNames: true,
            null,
            []);

        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(suggestions);

        // The names are padded to the widest, so the marks line up; the descriptions are in the pane, not the row.
        Assert.Equal(new[] { "name", "port  *", "old", "Other key…" }, rows.Select(row => row.Text).ToArray());
        Assert.Equal(new[] { false, false, true, false }, rows.Select(row => row.Dim).ToArray());
        Assert.Equal(new[] { false, false, false, true }, rows.Select(row => row.Extra).ToArray());
        Assert.Same(nameHelp, rows[0].Help);
        Assert.Same(portHelp, rows[1].Help);
        Assert.Same(oldHelp, rows[2].Help);
        Assert.Null(rows[3].Help);
        Assert.All(rows, row => Assert.Null(row.Description));
    }

    [Fact]
    public void A_long_name_is_shown_whole_and_the_short_names_pad_to_the_name_column_limit()
    {
        var suggestions = new ChildSuggestions(
            [
                new Suggestion("a_very_long_property_name_over_twenty_four", new SchemaHelp(), Required: true),
                new Suggestion("id", new SchemaHelp(), Required: true),
            ],
            [],
            OtherNames: false,
            null,
            []);

        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(suggestions);

        // The name column is at most 24 columns: the long name is not cut, and the short one is padded to the column, then the mark.
        Assert.Equal("a_very_long_property_name_over_twenty_four  *", rows[0].Text);
        Assert.Equal("id".PadRight(24) + "  *", rows[1].Text);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void A_wide_name_is_padded_by_display_width_not_by_characters()
    {
        var suggestions = new ChildSuggestions(
            [
                new Suggestion("名前", new SchemaHelp(), Required: true),
                new Suggestion("ab", new SchemaHelp(), Required: true),
            ],
            [],
            OtherNames: false,
            null,
            []);

        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(suggestions);

        // "名前" is four columns and two characters: the column is four columns wide, so "ab" pads to four columns, not to two.
        Assert.Equal("名前  *", rows[0].Text);
        Assert.Equal("ab    *", rows[1].Text);
        Assert.Equal(7, TextWidth.Columns(rows[1].Text));
        Assert.Equal(7, TextWidth.Columns(rows[0].Text));
    }

    [Fact]
    public void No_suggestions_and_no_other_names_give_no_rows()
    {
        Assert.Empty(SuggestionRows.Properties(ChildSuggestions.Empty));
    }

    [Fact]
    public void A_variant_row_is_the_title_and_its_help_is_for_the_pane()
    {
        var commandHelp = new SchemaHelp { Description = "Runs a program." };
        var groupHelp = new SchemaHelp();
        var suggestions = new ChildSuggestions(
            [],
            [],
            false,
            null,
            [
                new ArrayVariant("Command", commandHelp, []),
                new ArrayVariant("Group", groupHelp, []),
            ]);

        IReadOnlyList<ListRow> rows = SuggestionRows.Variants(suggestions);

        Assert.Equal(new[] { "Command", "Group" }, rows.Select(row => row.Text).ToArray());
        Assert.Same(commandHelp, rows[0].Help);
        Assert.Same(groupHelp, rows[1].Help);
        Assert.All(rows, row => Assert.False(row.Extra || row.Dim));
    }

    // ----- Skeleton edits -----

    [Fact]
    public void A_scalar_skeleton_inserts_the_same_text_as_the_add_dialog_does_for_that_kind()
    {
        const string text = "{\"a\": 1}";
        ConfigDocument document = Document(text);
        NodePath root = RootValue;
        int index = document.Resolve(root)!.Children.Count;

        SkeletonEdit? skeleton = SkeletonInsert.Build(document, root, index, "name", new NewValue(JsonValueKind.String, "\"\"", []));
        EditOp existing = AddKinds.Build(document.Resolve(root)!, index, new AddRequest(AddKind.String, "name", string.Empty));

        Assert.NotNull(skeleton);
        Assert.Equal(Applied(document, existing), Applied(document, skeleton.Edit));
        Assert.Equal("{\"a\": 1, \"name\": \"\"}", Applied(document, skeleton.Edit));
    }

    [Fact]
    public void An_object_skeleton_inserts_its_required_members_in_one_edit_with_the_exact_text()
    {
        ConfigDocument document = Document("{\"a\": 1}");
        var value = new NewValue(
            JsonValueKind.Object,
            null,
            [
                ("host", new NewValue(JsonValueKind.String, "\"\"", [])),
                ("port", new NewValue(JsonValueKind.Number, "8080", [])),
            ]);

        SkeletonEdit? skeleton = SkeletonInsert.Build(document, RootValue, 1, "server", value);

        Assert.NotNull(skeleton);
        Assert.Equal("{\"a\": 1, \"server\": {\"host\": \"\", \"port\": 8080}}", Applied(document, skeleton.Edit));
        Assert.Equal(NodePath.Empty.Append(new ItemStep(0)).Append(new MemberStep("server", 0)), skeleton.Node);
    }

    [Fact]
    public void Nested_required_members_are_inserted_inside_their_containers_and_a_default_string_is_unquoted()
    {
        ConfigDocument document = Document("{}");
        var value = new NewValue(
            JsonValueKind.Object,
            null,
            [
                ("inner", new NewValue(JsonValueKind.Object, null, [("x", new NewValue(JsonValueKind.False, "false", []))])),
                ("label", new NewValue(JsonValueKind.String, "\"a\\\"b\"", [])),
            ]);

        SkeletonEdit? skeleton = SkeletonInsert.Build(document, RootValue, 0, "block", value);

        Assert.NotNull(skeleton);
        Assert.Equal("{\"block\": {\"inner\": {\"x\": false}, \"label\": \"a\\\"b\"}}", Applied(document, skeleton.Edit));
    }

    [Fact]
    public void An_item_skeleton_is_inserted_at_its_index_and_its_node_is_that_item()
    {
        ConfigDocument document = Document("[1, 2]");
        var value = new NewValue(JsonValueKind.Object, null, [("program", new NewValue(JsonValueKind.String, "\"\"", []))]);

        SkeletonEdit? skeleton = SkeletonInsert.Build(document, RootValue, 2, null, value);

        Assert.NotNull(skeleton);
        Assert.Equal("[1, 2, {\"program\": \"\"}]", Applied(document, skeleton.Edit));
        Assert.Equal(RootValue.Append(new ItemStep(2)), skeleton.Node);
        DocNode? inserted = document.Apply(skeleton.Edit).Document.Resolve(skeleton.Node);
        Assert.NotNull(inserted);
        Assert.Equal(JsonValueKind.Object, inserted.JsonKind);
    }

    [Fact]
    public void The_skeleton_is_one_undo_step_and_undo_restores_the_file()
    {
        string path = Path.Combine(_folder, "config.json");
        File.WriteAllText(path, "{\"a\": 1}\n");
        var controller = new EditController(DocumentFile.Open(path, Json));
        var value = new NewValue(JsonValueKind.Object, null, [("host", new NewValue(JsonValueKind.String, "\"\"", [])), ("port", new NewValue(JsonValueKind.Number, "8080", []))]);
        SkeletonEdit? skeleton = SkeletonInsert.Build(controller.Document, RootValue, 1, "server", value);
        Assert.NotNull(skeleton);

        Assert.NotNull(controller.Apply(skeleton.Edit, out string? error));
        Assert.Null(error);
        // The document writes a container that gets members across lines, as it does for any container with children.
        Assert.Equal("{\"a\": 1, \"server\": {\n  \"host\": \"\",\n  \"port\": 8080\n}}\n", controller.Document.Source.Text);

        controller.Undo();

        Assert.Equal("{\"a\": 1}\n", controller.Document.Source.Text);
        Assert.False(controller.CanUndo);
    }

    // ----- Table extra columns -----

    [Fact]
    public void Extra_columns_come_after_the_rows_keys_are_missing_in_every_row_and_a_name_a_row_has_is_not_repeated()
    {
        ConfigDocument document = Document("[{\"name\": \"a\"}, {\"name\": \"b\"}]");

        TableModel? table = TableModel.TryCreate(document, RootValue, [new TableExtra("port", null), new TableExtra("name", null)]);

        Assert.NotNull(table);
        Assert.Equal(["name", "port"], table.Columns.Select(column => column.Name));
        for (int row = 0; row < table.Rows.Count; row++)
        {
            Assert.True(table.Cell(row, 1).IsMissing);
        }

        Assert.Equal(["name"], TableModel.TryCreate(document, RootValue)!.Columns.Select(column => column.Name));
    }

    [Fact]
    public void A_missing_cell_of_a_schema_column_without_values_takes_the_schemas_kind()
    {
        ConfigDocument document = Document("[{\"name\": \"a\"}, {\"name\": \"b\"}]");
        TableModel table = TableModel.TryCreate(document, RootValue, [new TableExtra("port", JsonValueKind.Number)])!;

        Assert.Equal(JsonValueKind.Number, table.MissingKind(1));
        string applied = Applied(document, table.EditCell(0, 1, "8080"));
        Assert.Equal("[{\"name\": \"a\", \"port\": 8080}, {\"name\": \"b\"}]", applied);
    }

    // ----- Add kinds -----

    [Fact]
    public void The_add_kinds_limited_to_a_schema_keep_the_dialogs_order_and_drop_comments()
    {
        ConfigDocument document = Document("{\"a\": 1}");
        IReadOnlyList<AddKind> offered = AddKinds.For(document, document.Resolve(RootValue)!);

        IReadOnlyList<AddKind> limited = AddKinds.Allowed(offered, [JsonValueKind.Object, JsonValueKind.String]);

        Assert.Equal([AddKind.String, AddKind.Object], limited);
        Assert.Null(AddKinds.JsonKindOf(AddKind.LineComment));
        Assert.Equal(AddKind.True, AddKinds.AddKindOf(JsonValueKind.True));
    }

    private static ConfigDocument Document(string text) => ConfigDocument.Load(Encoding.UTF8.GetBytes(text), null, Json);

    private static string Applied(ConfigDocument document, EditOp op) => document.Apply(op).Document.Source.Text;
}
