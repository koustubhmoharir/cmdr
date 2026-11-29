using System.Text;
using Cfgedit.Core.Model;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The schema-aware adds in the window: the property list (a, i, A, I on an object), the single-kind insert (the editor on a scalar, the
/// summary on a container, one undo step), the Add dialog with several kinds, Other key…, Esc, the variants of an array, the type menu's
/// separator, the table's extra column, and the documents without a schema (the adds as before). The schema is a cmdr-like test schema written
/// beside each document; the documents are temp files.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string AddSchemaName = "cfg.schema.json";

    // Required first, then the schema's order, deprecated last. The rows of the list for WithName, in order:
    // 0 port (required), 1 label, 2 stop, 3 defaults, 4 tags, 5 items, 6 servers, 7 old (dim), 8 Other key….
    private const string AddSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "required": ["port"],
          "properties": {
            "name": { "type": "string", "description": "The name." },
            "label": { "type": "string", "description": "A label." },
            "port": { "type": "integer", "description": "The port." },
            "stop": { "type": "object", "description": "How to stop.", "required": ["method"],
              "properties": { "method": { "enum": ["ctrlC", "kill"] } } },
            "defaults": { "type": "object", "description": "Defaults.", "default": { "host": "a", "tags": ["x"] } },
            "old": { "type": "string", "description": "Old.", "deprecated": true },
            "tags": { "type": ["string", "integer"] },
            "items": { "type": "array", "items": { "oneOf": [
              { "title": "Command", "description": "Runs a program.", "type": "object", "required": ["program"],
                "properties": { "program": { "type": "string" } } },
              { "title": "Group", "type": "object", "required": ["name"], "properties": { "name": { "type": "string" } } } ] } },
            "servers": { "type": "array", "items": { "type": "object", "required": ["port"],
              "properties": { "name": { "type": "string" }, "port": { "type": "integer" } } } }
          }
        }
        """;

    private const int LabelRow = 1;
    private const int StopRow = 2;
    private const int DefaultsRow = 3;
    private const int TagsRow = 4;
    private const int OtherKeyRow = 8;

    private const string WithName = "{\n  \"name\": \"web\"\n}\n";

    [Fact]
    public void a_on_a_member_lists_the_properties_with_the_required_mark_and_the_deprecated_one_dim()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        TerminalScreen? shown = null;
        string? title = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the property list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        title = ((ListRowsDialog)view).Title;
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('a'));
                list.Finish();
            });

        Assert.Equal("$", title);
        Assert.NotNull(shown);
        string drawn = Drawn(shown);
        // The names are padded to "defaults", the widest, so the required mark lines up. The descriptions are in the detail pane, which describes
        // the highlighted row (the first: port).
        Assert.Contains("port      *", drawn, StringComparison.Ordinal);
        Assert.Contains("label", drawn, StringComparison.Ordinal);
        Assert.Contains("stop", drawn, StringComparison.Ordinal);
        Assert.Contains("The port.", drawn, StringComparison.Ordinal);
        Assert.Contains("Other key…", drawn, StringComparison.Ordinal);
        Assert.True(StyleOf(shown, "old").HasFlag(TextStyle.Faint));
        Assert.False(StyleOf(shown, "port").HasFlag(TextStyle.Faint));
        Assert.Equal(WithName, Text(session));
    }

    [Fact]
    public void Enter_on_a_single_kind_string_inserts_it_with_the_editor_open_and_one_undo_removes_it()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        string? inserted = null;
        bool editing = false;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) => PickRow(app, w, LabelRow, Key.CursorDown, new Key('a')),
            (_, w) =>
            {
                inserted = DocumentText(w);
                editing = w.Tree.IsEditing;
            },
            (_, w) => Keys(w, Key.Esc),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.True(editing);
        Assert.Equal("{\n  \"name\": \"web\",\n  \"label\": \"\"\n}\n", inserted);
        Assert.Equal(WithName, Text(session));
    }

    [Fact]
    public void Enter_on_a_required_object_inserts_its_skeleton_as_one_undo_step_with_the_summary_under_the_cursor()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        string? inserted = null;
        bool editing = true;
        bool onSummary = false;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) => PickRow(app, w, StopRow, Key.CursorDown, new Key('a')),
            (_, w) =>
            {
                inserted = DocumentText(w);
                editing = w.Tree.IsEditing;
                onSummary = w.Tree.CursorDocPart?.Kind == PartKind.Summary;
            },
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.False(editing);
        Assert.True(onSummary);
        Assert.Equal("{\n  \"name\": \"web\",\n  \"stop\": {\n    \"method\": \"ctrlC\"\n  }\n}\n", inserted);
        Assert.Equal(WithName, Text(session));
    }

    [Fact]
    public void Enter_on_a_property_with_an_object_default_inserts_the_default_members_as_one_undo_step()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        string? inserted = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) => PickRow(app, w, DefaultsRow, Key.CursorDown, new Key('a')),
            (_, w) => inserted = DocumentText(w),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Equal("{\n  \"name\": \"web\",\n  \"defaults\": {\n    \"host\": \"a\",\n    \"tags\": [\n      \"x\"\n    ]\n  }\n}\n", inserted);
        Assert.Equal(WithName, Text(session));
    }

    [Fact]
    public void Several_kinds_open_the_add_dialog_with_the_key_filled_in_and_the_skeletons_kind_chosen()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        string? name = null;
        AddKind? kind = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        name = ((AddDialog)view).NameField.Text;
                        kind = ((AddDialog)view).Kind;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                PickRow(app, w, TagsRow, Key.CursorDown, new Key('a'));
                dialog.Finish();
            });

        Assert.Equal("tags", name);
        Assert.Equal(AddKind.String, kind);
        Assert.Equal("{\n  \"name\": \"web\",\n  \"tags\": \"\"\n}\n", Text(session));
    }

    [Fact]
    public void Other_key_opens_the_plain_add_dialog_with_no_key_filled_in()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        string? name = null;
        string? title = null;

        RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        name = ((AddDialog)view).NameField.Text;
                        title = ((AddDialog)view).Title;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                PickRow(app, w, OtherKeyRow, Key.CursorDown, new Key('a'));
                dialog.Finish();
            });

        Assert.Equal(string.Empty, name);
        Assert.Equal("Add after $.name", title);
    }

    [Fact]
    public void Esc_in_the_property_list_adds_nothing()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view => view.NewKeyDownEvent(Key.Esc), null);
                Keys(w, Key.CursorDown, new Key('a'));
                list.Finish();
            });

        Assert.Equal(WithName, Text(session));
    }

    [Fact]
    public void a_and_i_put_the_member_after_and_before_the_cursor_node()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));

        Session after = RunSchema(file, Schema(schemaOption: SchemaPath(file)), 80, 24, (app, w) => PickRow(app, w, LabelRow, Key.CursorDown, new Key('a')));
        Assert.Equal("{\n  \"name\": \"web\",\n  \"label\": \"\"\n}\n", Text(after));

        OpenedFile second = OpenSchema(WithName, (AddSchemaName, AddSchema));
        Session before = RunSchema(second, Schema(schemaOption: SchemaPath(second)), 80, 24, (app, w) => PickRow(app, w, LabelRow, Key.CursorDown, new Key('i')));
        Assert.Equal("{\n  \"label\": \"\",\n  \"name\": \"web\"\n}\n", Text(before));
    }

    [Fact]
    public void A_and_I_put_the_member_last_and_first_in_the_object()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));

        Session last = RunSchema(file, Schema(schemaOption: SchemaPath(file)), 80, 24, (app, w) => PickRow(app, w, LabelRow, new Key('A')));
        Assert.Equal("{\n  \"name\": \"web\",\n  \"label\": \"\"\n}\n", Text(last));

        OpenedFile second = OpenSchema(WithName, (AddSchemaName, AddSchema));
        Session first = RunSchema(second, Schema(schemaOption: SchemaPath(second)), 80, 24, (app, w) => PickRow(app, w, LabelRow, new Key('I')));
        Assert.Equal("{\n  \"label\": \"\",\n  \"name\": \"web\"\n}\n", Text(first));
    }

    [Fact]
    public void A_on_an_empty_array_with_variants_lists_them_and_inserts_the_chosen_variant()
    {
        OpenedFile file = OpenSchema("{\n  \"items\": []\n}\n", (AddSchemaName, AddSchema));
        string? title = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the variant list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        title = ((ListRowsDialog)view).Title;
                        ((ListRowsDialog)view).List.SelectedItem = 0;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('A'));
                list.Finish();
            });

        Assert.Equal("$.items", title);
        Assert.Equal("{\n  \"items\": [\n    {\n      \"program\": \"\"\n    }\n  ]\n}\n", Text(session));
    }

    // The variants have no type: their kinds come from their keywords (required, properties), so the chosen variant is an object.
    private const string UntypedVariantsSchema =
        "{\"type\":\"object\",\"properties\":{\"commands\":{\"type\":\"array\",\"items\":{\"oneOf\":["
        + "{\"title\":\"Command\",\"required\":[\"program\"],\"properties\":{\"program\":{\"type\":\"string\"}}},"
        + "{\"title\":\"Group\",\"required\":[\"name\"],\"properties\":{\"name\":{\"type\":\"string\"}}}]}}}}";

    [Fact]
    public void A_variant_without_a_type_inserts_an_object_from_its_keywords()
    {
        OpenedFile file = OpenSchema("{\n  \"commands\": []\n}\n", (AddSchemaName, UntypedVariantsSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the variant list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        ((ListRowsDialog)view).List.SelectedItem = 0;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('A'));
                list.Finish();
            });

        Assert.Equal("{\n  \"commands\": [\n    {\n      \"program\": \"\"\n    }\n  ]\n}\n", DocumentText(session));
    }

    [Fact]
    public void The_type_menu_lists_the_allowed_kinds_first_then_the_separator_and_the_down_key_steps_over_it()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, AddSchema));
        int? afterDown = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var menu = new DialogWatch(
                    app,
                    "the type menu",
                    view => view is ChoiceDialog,
                    view =>
                    {
                        Terminal.Gui.Views.ListView list = ((ChoiceDialog)view).List;
                        view.NewKeyDownEvent(Key.CursorDown);
                        afterDown = list.SelectedItem;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('t'));
                menu.Finish();
            });

        // The name is a string: the first allowed row is string (index 0), the separator is row 1, and Down goes to number (row 2).
        Assert.Equal(2, afterDown);
        Assert.Equal("{\n  \"name\": 0\n}\n", Text(session));
    }

    [Fact]
    public void A_table_of_an_array_of_objects_with_a_schema_has_the_required_column_and_a_typed_cell_writes_a_number()
    {
        const string servers = "{\n  \"servers\": [\n    {\n      \"name\": \"a\"\n    }\n  ]\n}\n";
        OpenedFile file = OpenSchema(servers, (AddSchemaName, AddSchema));
        string? header = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (_, w) => Keys(w, Key.CursorDown, new Key('T')),
            (app, w) => header = Drawn(TerminalHarness.Snapshot(app, w, 80, 24)),
            (_, w) => Keys(w, Key.CursorRight, Key.Enter),
            (_, w) => Type(w, "8080"),
            (_, w) => Keys(w, Key.Enter));

        Assert.NotNull(header);
        Assert.Contains("port", header, StringComparison.Ordinal);
        Assert.Equal("{\n  \"servers\": [\n    {\n      \"name\": \"a\",\n      \"port\": 8080\n    }\n  ]\n}\n", DocumentText(session));
    }

    [Fact]
    public void Without_a_schema_a_member_adds_through_the_plain_add_dialog()
    {
        OpenedFile file = Open("plain.json", WithName);
        string? title = null;

        RunSchema(
            file,
            Schema(noSchema: true),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        title = ((AddDialog)view).Title;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('a'));
                dialog.Finish();
            });

        Assert.Equal("Add after $.name", title);
    }

    [Fact]
    public void A_yaml_mapping_adds_through_the_plain_add_dialog_even_with_a_schema_file_beside_it()
    {
        OpenedFile file = Open("config.yaml", "name: web\n");
        string? title = null;

        RunSchema(
            file,
            Schema(),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        title = ((AddDialog)view).Title;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('a'));
                dialog.Finish();
            });

        Assert.Equal("Add after name", title);
    }

    [Fact]
    public void A_toml_table_adds_through_the_plain_add_dialog_even_with_a_schema_file_beside_it()
    {
        OpenedFile file = Open("config.toml", "name = \"web\"\n");
        string? title = null;

        RunSchema(
            file,
            Schema(),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        title = ((AddDialog)view).Title;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.CursorDown, new Key('a'));
                dialog.Finish();
            });

        Assert.Equal("Add after name", title);
    }

    private static string SchemaPath(OpenedFile file) => Path.Combine(Path.GetDirectoryName(file.Path)!, AddSchemaName);

    // A property that allows a string or null is one kind to the add: it inserts at once, as a string property does. The other properties:
    // [string, number] has two kinds and keeps the Add dialog; a null default makes the skeleton null, which the add inserts as it is.
    private const string NullableSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "properties": {
            "note": { "type": ["string", "null"], "description": "A note." },
            "pair": { "type": ["string", "number"], "description": "A string or a number." },
            "nothing": { "type": ["string", "null"], "default": null, "description": "Null by default." }
          }
        }
        """;

    private const string CmdrCommandDocument = """
        {
          "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json",
          "groups": [
            {
              "name": "g",
              "items": [
                {
                  "name": "a",
                  "program": "x"
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void Adding_a_string_or_null_description_to_a_cmdr_command_inserts_it_at_once_with_the_editor_open_and_no_add_dialog()
    {
        OpenedFile file = OpenSchema(CmdrCommandDocument);
        string? inserted = null;
        bool editing = false;

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (app, w) =>
            {
                using var add = new DialogWatch(app, "the add dialog", view => view is AddDialog, view => view.NewKeyDownEvent(Key.Esc), null);
                // Down to items, z expands it, Down to items[0], z expands the Command, Down to its name: a on the name lists the Command's
                // missing names, description first.
                PickRow(app, w, 0, [.. Enumerable.Repeat(Key.CursorDown, 5), new Key('z'), Key.CursorDown, new Key('z'), Key.CursorDown, new Key('a')]);
                add.Finish(expectOpened: false);
            },
            (_, w) =>
            {
                inserted = DocumentText(w);
                editing = w.Tree.IsEditing;
            },
            (_, w) => Keys(w, Key.Esc),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.True(editing);
        Assert.Equal(
            "{\n  \"$schema\": \"https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json\",\n  \"groups\": [\n    {\n      \"name\": \"g\",\n      \"items\": [\n        {\n          \"name\": \"a\",\n          \"description\": \"\",\n          \"program\": \"x\"\n        }\n      ]\n    }\n  ]\n}",
            inserted);
        Assert.Equal(CmdrCommandDocument, Text(session));
    }

    [Fact]
    public void A_string_or_number_property_still_opens_the_add_dialog_with_its_kinds()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, NullableSchema));
        string? name = null;

        RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        name = ((AddDialog)view).NameField.Text;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                PickRow(app, w, 1, Key.CursorDown, new Key('a'));
                dialog.Finish();
            });

        Assert.Equal("pair", name);
    }

    [Fact]
    public void A_string_or_null_property_with_a_null_default_inserts_null_at_once_with_no_add_dialog()
    {
        OpenedFile file = OpenSchema(WithName, (AddSchemaName, NullableSchema));
        string? inserted = null;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaPath(file)),
            80,
            24,
            (app, w) =>
            {
                using var add = new DialogWatch(app, "the add dialog", view => view is AddDialog, view => view.NewKeyDownEvent(Key.Esc), null);
                PickRow(app, w, 2, Key.CursorDown, new Key('a'));
                add.Finish(expectOpened: false);
            },
            (_, w) => inserted = DocumentText(w),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Equal("{\n  \"name\": \"web\",\n  \"nothing\": null\n}\n", inserted);
        Assert.Equal(WithName, Text(session));
    }

    private static string DocumentText(MainWindow window) => Encoding.UTF8.GetString(window.Tree.Document!.Source.Encode());

    // Opens the property list (or the list the keys open), picks the row and returns when the list has closed.
    private static void PickRow(IApplication app, MainWindow window, int row, params Key[] keys)
    {
        using var list = new DialogWatch(
            app,
            "the list",
            view => view is ListRowsDialog,
            view =>
            {
                ((ListRowsDialog)view).List.SelectedItem = row;
                view.NewKeyDownEvent(Key.Enter);
            },
            null);
        Keys(window, keys);
        list.Finish();
    }
}
