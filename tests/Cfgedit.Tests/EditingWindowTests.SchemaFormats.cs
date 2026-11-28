using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The schema features for YAML and TOML documents, as drawn: the marks and F8 (a problem in the second document of a YAML stream, an alias row
/// that shows its expansion's problem, a TOML table's member), F1 and the value choice list, the schema-aware adds (a required-member mapping
/// skeleton, a property of a TOML header table, <c>integer</c> against <c>number</c>, a null-only TOML property refused), the type menus' order,
/// and the reference written into the file (the YAML modeline, the TOML <c>#:schema</c> line) as one undo step. Schemas and documents are temp files.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string FormatSchemaName = "app.schema.json";

    // The YAML schema: a port that is too large, a mode with two values, and a stop mapping with a required method.
    private const string YamlSchema = """
        {
          "type": "object",
          "properties": {
            "name": { "type": "string" },
            "port": { "type": "integer", "maximum": 65535, "description": "The port." },
            "mode": { "description": "How fast.", "enum": ["fast", "slow"] },
            "stop": { "type": "object", "required": ["method"],
              "properties": { "method": { "enum": ["ctrlC", "kill"] } } }
          }
        }
        """;

    // The TOML schema: a server table with a port that is too large, a float and an integer, and a property that only null allows.
    private const string TomlSchema = """
        {
          "type": "object",
          "properties": {
            "server": { "type": "object",
              "properties": {
                "host": { "type": "string" },
                "port": { "type": "integer", "maximum": 65535, "description": "The port." },
                "ratio": { "type": "number" },
                "count": { "type": "integer" },
                "gone": { "type": "null" }
              } } } }
        """;

    private const string MaxPortMessage = "70000 is above the maximum 65535";

    // ----- Marks, F8 and the alias row -----

    [Fact]
    public void A_problem_in_the_second_document_of_a_yaml_stream_is_marked_and_F8_shows_its_message()
    {
        OpenedFile file = OpenFormat("config.yaml", "---\nname: web\n---\nport: 70000\n", (FormatSchemaName, YamlSchema));
        string help = string.Empty;

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (_, w) => Keys(w, Key.F8),
            (app, w) =>
            {
                // F1 on the second document's port: its schema help comes from that document's own root.
                using var dialog = new DialogWatch(app, "the help", view => view is ListRowsDialog, view =>
                {
                    help = Drawn(TerminalHarness.Snapshot(app, view, 80, 24));
                    view.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, Key.F1);
                dialog.Finish();
            });

        TerminalScreen screen = session.Screens[1];
        Assert.Contains("✗ 1", session.Screens[^1].Text(0), StringComparison.Ordinal);
        Assert.StartsWith("│✗", screen.Text(screen.RowOf("port: 70000")), StringComparison.Ordinal);
        Assert.Contains("✗ " + MaxPortMessage, Drawn(screen), StringComparison.Ordinal);
        Assert.Equal(" ", screen.Cells[screen.RowOf("name: web")][1].Grapheme);
        Assert.Contains("The port.", help, StringComparison.Ordinal);
    }

    [Fact]
    public void An_alias_row_shows_the_problem_of_its_expansion_on_the_alias()
    {
        // The alias is the port: its expansion (70000) is above the maximum, and the problem shows on the alias row.
        OpenedFile file = OpenFormat("config.yaml", "base: &b 70000\nport: *b\n", (FormatSchemaName, YamlSchema));

        TerminalScreen screen = RunSchema(file, Schema(schemaOption: SchemaOf(file)), 80, 24).Screens[0];

        Assert.StartsWith("│✗", screen.Text(screen.RowOf("port: *b")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_problem_in_a_toml_table_is_marked_and_F8_moves_to_it()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\nport = 70000\n", (FormatSchemaName, TomlSchema));

        Session session = RunSchema(file, Schema(schemaOption: SchemaOf(file)), 80, 24, (_, w) => Keys(w, Key.F8));

        TerminalScreen screen = session.Screens[^1];
        Assert.Contains("✗ 1", screen.Text(0), StringComparison.Ordinal);
        Assert.StartsWith("│✗", screen.Text(screen.RowOf("port = 70000")), StringComparison.Ordinal);
        Assert.Contains("✗ " + MaxPortMessage, Drawn(screen), StringComparison.Ordinal);
    }

    // ----- F1 and the value choice list -----

    [Fact]
    public void F1_on_a_yaml_key_shows_the_schema_description_and_the_allowed_values()
    {
        OpenedFile file = OpenFormat("config.yaml", "name: web\nmode: fast\n", (FormatSchemaName, YamlSchema));
        string shown = string.Empty;

        RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(app, "the help", view => view is ListRowsDialog, view =>
                {
                    shown = Drawn(TerminalHarness.Snapshot(app, view, 80, 24));
                    view.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, Key.CursorDown, Key.CursorDown, Key.F1);
                help.Finish();
            });

        Assert.Contains("How fast.", shown, StringComparison.Ordinal);
        Assert.Contains("fast", shown, StringComparison.Ordinal);
        Assert.Contains("slow", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_on_a_yaml_scalar_with_allowed_values_chooses_slow_and_writes_it_as_one_edit()
    {
        OpenedFile file = OpenFormat("config.yaml", "name: web\nmode: fast\n", (FormatSchemaName, YamlSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the value list", view => view is ListRowsDialog, view =>
                {
                    ((ListRowsDialog)view).List.SelectedItem = 1;
                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter);
                list.Finish();
            });

        Assert.Equal("name: web\nmode: slow\n", Text(session));
    }

    [Fact]
    public void Ctrl_Space_in_a_yaml_field_fills_the_allowed_value_without_committing_it()
    {
        OpenedFile file = OpenFormat("config.yaml", "name: web\nmode: fast\n", (FormatSchemaName, YamlSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) =>
            {
                // Enter opens the value list; its last row, Edit as text…, opens the field on the value.
                using var list = new DialogWatch(app, "the value list", view => view is ListRowsDialog, view =>
                {
                    ((ListRowsDialog)view).List.SelectedItem = 2;
                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter);
                list.Finish();
            },
            (app, w) =>
            {
                using var suggestions = new DialogWatch(app, "the suggestions", view => view is ListRowsDialog, view =>
                {
                    ((ListRowsDialog)view).List.SelectedItem = 1;
                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.Space.WithCtrl);
                suggestions.Finish();
            },
            (_, w) => Assert.Equal("name: web\nmode: fast\n", DocumentText(w)));

        Assert.Equal("name: web\nmode: fast\n", Text(session));
    }

    // ----- Live warning -----

    [Fact]
    public void A_typed_yaml_value_the_schema_rejects_shows_a_warning_after_the_debounce_and_changes_nothing()
    {
        OpenedFile file = OpenFormat("config.yaml", "name: web\nport: 8080\n", (FormatSchemaName, YamlSchema));
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            Schema(schemaOption: SchemaOf(file)),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "70000");
            },
            (_, w) => timers.Fire(Debounce));

        Assert.Equal(0, timers.Count(Debounce));
        Assert.StartsWith("! " + MaxPortMessage, session.Screens[^1].Text(DetailLineRow).TrimEnd(), StringComparison.Ordinal);
        Assert.Equal("name: web\nport: 8080\n", Text(session));
    }

    [Fact]
    public void A_typed_toml_value_the_schema_rejects_shows_a_warning_after_the_debounce_and_changes_nothing()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\nport = 8080\n", (FormatSchemaName, TomlSchema));
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            Schema(schemaOption: SchemaOf(file)),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "70000");
            },
            (_, w) => timers.Fire(Debounce));

        Assert.Equal(0, timers.Count(Debounce));
        Assert.StartsWith("! " + MaxPortMessage, session.Screens[^1].Text(DetailLineRow).TrimEnd(), StringComparison.Ordinal);
        Assert.Equal("[server]\nport = 8080\n", Text(session));
    }

    // ----- Adds -----

    [Fact]
    public void Adding_a_yaml_object_with_a_required_member_inserts_the_mapping_skeleton_as_one_edit()
    {
        OpenedFile file = OpenFormat("config.yaml", "name: web\n", (FormatSchemaName, YamlSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) => PickRow(app, w, 2, Key.CursorDown, new Key('a')),
            (_, w) => Assert.Equal("name: web\nstop:\n  method: ctrlC\n", DocumentText(w)),
            (_, w) => Keys(w, Key.Z.WithCtrl),
            (_, w) => Assert.Equal("name: web\n", DocumentText(w)));

        Assert.Equal("name: web\n", Text(session));
    }

    [Fact]
    public void A_yaml_type_menu_lists_the_allowed_kinds_first_then_a_separator_then_the_others()
    {
        OpenedFile file = OpenFormat("config.yaml", "port: 8080\n", (FormatSchemaName, YamlSchema));
        TerminalScreen? shown = null;

        RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) =>
            {
                using var menu = new DialogWatch(app, "the type menu", view => view is ChoiceDialog, view =>
                {
                    shown = TerminalHarness.Snapshot(app, view, 80, 24);
                    view.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, Key.CursorDown, new Key('t'));
                menu.Finish();
            });

        TerminalScreen screen = shown!;
        int number = screen.RowOf("number");
        int separator = SeparatorRow(screen);
        Assert.True(number < separator, "the allowed kind comes before the separator");
        Assert.True(separator < screen.RowOf("string"), "the others come after the separator");
        Assert.True(screen.RowOf("string") < screen.RowOf("boolean"));
        Assert.True(screen.RowOf("boolean") < screen.RowOf("null"));
        Assert.True(screen.RowOf("null") < screen.RowOf("mapping"));
        Assert.True(screen.RowOf("mapping") < screen.RowOf("sequence"));
    }

    [Fact]
    public void Writing_the_yaml_reference_inserts_the_modeline_as_the_first_line_and_Ctrl_Z_removes_it()
    {
        OpenedFile file = OpenFormat("config.yaml", "name: web\n");
        string settings = SettingsBeside(file);

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) => AskUrlAndAnswerYes(app, w, "schemas/app.schema.json"),
            (_, w) => Assert.Equal("# yaml-language-server: $schema=schemas/app.schema.json\nname: web\n", DocumentText(w)),
            (_, w) => Keys(w, Key.Z.WithCtrl),
            (_, w) => Assert.Equal("name: web\n", DocumentText(w)));

        Assert.Equal("name: web\n", Text(session));
    }

    // ----- TOML -----

    [Fact]
    public void Adding_a_property_to_a_toml_header_table_appends_the_key_under_the_table()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\nhost = \"a\"\n", (FormatSchemaName, TomlSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) => PickRow(app, w, 2, Key.CursorDown, Key.CursorDown, new Key('a')));

        Assert.Equal("[server]\nhost = \"a\"\ncount = 0\n", Text(session));
    }

    [Fact]
    public void A_toml_number_property_is_inserted_as_a_float_and_an_integer_property_as_an_integer()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\nhost = \"a\"\n", (FormatSchemaName, TomlSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) => PickRow(app, w, 1, Key.CursorDown, Key.CursorDown, new Key('a')));

        Assert.Equal("[server]\nhost = \"a\"\nratio = 0.0\n", Text(session));
    }

    [Fact]
    public void The_toml_type_menu_lists_integer_first_for_an_integer_and_float_first_for_a_number()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\ncount = 1\nratio = 1.5\n", (FormatSchemaName, TomlSchema));
        var shown = new List<TerminalScreen>();

        RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) => OpenTypeMenu(app, w, shown, Key.CursorDown, Key.CursorDown),
            (app, w) => OpenTypeMenu(app, w, shown, Key.CursorDown));

        TerminalScreen count = shown[0];
        Assert.True(count.RowOf("integer") < SeparatorRow(count), "the integer comes before the separator");
        Assert.True(SeparatorRow(count) < count.RowOf("float"), "the float is among the others");
        TerminalScreen ratio = shown[1];
        Assert.True(ratio.RowOf("float") < SeparatorRow(ratio), "the float comes before the separator");
        Assert.True(SeparatorRow(ratio) < ratio.RowOf("integer"), "the integer is among the others");
    }

    [Fact]
    public void A_toml_property_that_only_null_allows_is_refused_with_the_message()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\nhost = \"a\"\n", (FormatSchemaName, TomlSchema));

        Session session = RunSchema(
            file,
            Schema(schemaOption: SchemaOf(file)),
            80,
            24,
            (app, w) => PickRow(app, w, 3, Key.CursorDown, Key.CursorDown, new Key('a')));

        Assert.Equal("[server]\nhost = \"a\"\n", Text(session));
        Assert.Contains("TOML has no null", Drawn(session.Screens[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public void Writing_the_toml_reference_inserts_the_schema_directive_as_the_first_line_and_Ctrl_Z_removes_it()
    {
        OpenedFile file = OpenFormat("config.toml", "[server]\nport = 1\n");
        string settings = SettingsBeside(file);

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) => AskUrlAndAnswerYes(app, w, "schemas/app.schema.json"),
            (_, w) => Assert.Equal("#:schema schemas/app.schema.json\n[server]\nport = 1\n", DocumentText(w)),
            (_, w) => Keys(w, Key.Z.WithCtrl),
            (_, w) => Assert.Equal("[server]\nport = 1\n", DocumentText(w)));

        Assert.Equal("[server]\nport = 1\n", Text(session));
    }

    // ----- Helpers -----

    // A document with the given name, and the files beside it. The folder is removed with the test.
    private OpenedFile OpenFormat(string name, string text, params (string Name, string Text)[] beside)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cfg-format-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        foreach ((string fileName, string content) in beside)
        {
            File.WriteAllText(Path.Combine(dir, fileName), content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new OpenedFile(path, DocumentFile.Open(path, Formats.ForPath(name)!));
    }

    // The schema beside a format test's document (the file the --schema option names).
    private static string SchemaOf(OpenedFile file) => Path.Combine(Path.GetDirectoryName(file.Path)!, FormatSchemaName);

    // The row of a type menu's separator: the dialog's wall, then the line. The window's own border is drawn with the same glyph, so it is not matched.
    private static int SeparatorRow(TerminalScreen screen) => screen.RowOf("┃" + ChoiceDialog.SeparatorLine[..3]);

    // The picker's URL row, the URL prompt's text, and Yes on the reference question.
    private static void AskUrlAndAnswerYes(IApplication app, MainWindow window, string url)
    {
        using var prompt = new DialogWatch(app, "the URL prompt", view => view is TextPromptDialog, view =>
        {
            ((TextPromptDialog)view).Field.Text = url;
            PressButton(view, "OK");
        }, null);
        using var question = new DialogWatch(app, "the reference question", IsDialogTitled("Schema reference"), view => PressButton(view, "Yes"), null);
        using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
        {
            foreach (char letter in "URL")
            {
                view.NewKeyDownEvent(new Key(letter));
            }

            view.NewKeyDownEvent(Key.Enter);
        }, null);
        Keys(window, Key.K.WithCtrl);
        picker.Finish();
        prompt.Finish();
        question.Finish();
    }

    // Opens the type menu of the cursor's value (after the cursor's keys), and keeps its drawn screen.
    private static void OpenTypeMenu(IApplication app, MainWindow window, List<TerminalScreen> into, params Key[] keys)
    {
        using var menu = new DialogWatch(app, "the type menu", view => view is ChoiceDialog, view =>
        {
            into.Add(TerminalHarness.Snapshot(app, view, 80, 24));
            view.NewKeyDownEvent(Key.Esc);
        }, null);
        Keys(window, keys.Append(new Key('t')).ToArray());
        menu.Finish();
    }
}
