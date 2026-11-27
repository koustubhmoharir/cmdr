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
    public void A_property_row_is_name_the_required_mark_and_the_description_on_one_line_and_the_other_names_row_last()
    {
        var suggestions = new ChildSuggestions(
            [
                new Suggestion("name", new SchemaHelp { Description = "The name." }, Required: false),
                new Suggestion("port", new SchemaHelp { Description = "Port\n  of  the\nserver" }, Required: true),
                new Suggestion("old", new SchemaHelp { Description = "x", Deprecated = "use name" }, Required: false),
            ],
            [],
            OtherNames: true,
            null,
            []);

        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(suggestions, 80);

        // The description starts in the same column on every row: the marker is "*" or a space.
        Assert.Equal(
            [
                new ListRow("name    The name.", Dim: false),
                new ListRow("port  * Port of the server", Dim: false),
                new ListRow("old     x", Dim: true),
                new ListRow("Other key…", Dim: false),
            ],
            rows);
    }

    [Fact]
    public void A_property_row_is_cut_by_display_width_with_an_ellipsis_and_a_row_without_a_description_ends_at_the_mark()
    {
        var suggestions = new ChildSuggestions(
            [
                new Suggestion("port", new SchemaHelp { Description = "Port of the server" }, Required: true),
                new Suggestion("id", new SchemaHelp(), Required: true),
            ],
            [],
            OtherNames: false,
            null,
            []);

        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(suggestions, 16);

        Assert.Equal("port  * Port of…", rows[0].Text);
        Assert.Equal(16, TextWidth.Columns(rows[0].Text));
        Assert.Equal("id    *", rows[1].Text);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void No_suggestions_and_no_other_names_give_no_rows()
    {
        Assert.Empty(SuggestionRows.Properties(ChildSuggestions.Empty, 80));
    }

    [Fact]
    public void A_variant_row_is_the_title_and_the_description_and_a_variant_without_one_is_the_title_alone()
    {
        var suggestions = new ChildSuggestions(
            [],
            [],
            false,
            null,
            [
                new ArrayVariant("Command", new SchemaHelp { Description = "Runs a program." }, []),
                new ArrayVariant("Group", new SchemaHelp(), []),
            ]);

        IReadOnlyList<ListRow> rows = SuggestionRows.Variants(suggestions, 80);

        Assert.Equal([new ListRow("Command  Runs a program.", Dim: false), new ListRow("Group", Dim: false)], rows);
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
