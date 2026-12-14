using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// Schema diagnostics in the window, as drawn: the title's counts, the gutter, the part colours, the detail line, F8 and Shift+F8, the problems
/// list (<c>!</c>) and its keys, the keys' refusal inside the inline editor, editing to fix and undo, the messages of a schema that fails or is
/// remote or a settings problem, and <c>--schema</c> and <c>--no-schema</c> reaching the window. Schemas and documents are temp files; no test
/// reads the user's settings file.
/// </summary>
public sealed partial class EditingWindowTests
{
    // Line 3 is a value the schema's maximum refuses; line 5 repeats "name", a warning; line 7 is a string the schema refuses.
    private const string SchemaDoc = "{\n  \"$schema\": \"app.schema.json\",\n  \"port\": 70000,\n  \"name\": \"web\",\n  \"name\": \"again\",\n  \"server\": {\n    \"host\": 5\n  }\n}";

    private const string AppSchema =
        "{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"integer\",\"maximum\":65535},\"name\":{\"type\":\"string\"},"
        + "\"server\":{\"type\":\"object\",\"properties\":{\"host\":{\"type\":\"string\"}}}}}";

    private const string PortMessage = "70000 is above the maximum 65535";
    private const string DuplicateMessage = "duplicate key; most readers use the last one";
    private const string HostMessage = "expected string, found number 5";

    // The amber of a warning, as TreeColors.Warning (xterm 179).
    private static readonly Color WarningColor = new(0xD7, 0xAF, 0x5F);

    // ----- Title, gutter and colours -----

    [Fact]
    public void The_schema_name_and_the_error_and_warning_counts_are_on_the_detail_line()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(file, Schema(), 80, 24);

        Assert.Contains("[jsonc] schema: app ✗ 2 ! 1", session.Screens[0].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void The_gutter_marks_the_rows_with_problems_in_column_one_and_leaves_the_others_blank()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        TerminalScreen screen = RunSchema(file, Schema(), 80, 24).Screens[0];

        Assert.StartsWith("✗", screen.Text(screen.RowOf("port: 70000")), StringComparison.Ordinal);
        Assert.StartsWith("!", screen.Text(screen.RowOf("name: again")), StringComparison.Ordinal);
        Assert.StartsWith("✗", screen.Text(screen.RowOf("host: 5")), StringComparison.Ordinal);
        Assert.Equal(" ", screen.Cells[screen.RowOf("name: web")][0].Grapheme);
        Assert.Equal(" ", screen.Cells[screen.RowOf("$schema")][0].Grapheme);
    }

    [Fact]
    public void A_collapsed_row_with_a_problem_below_shows_a_dim_dot_and_the_problem_is_hidden_with_it()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Enumerable.Repeat(Key.CursorDown, 5).ToArray()),
            (_, w) => Keys(w, Key.Space));

        TerminalScreen collapsed = session.Screens[^1];
        int row = collapsed.RowOf("server");
        Assert.Equal("•", collapsed.Cells[row][0].Grapheme);
        Assert.True(collapsed.Cells[row][0].Attribute.Style.HasFlag(TextStyle.Faint));
        Assert.DoesNotContain("host: 5", Drawn(collapsed), StringComparison.Ordinal);
    }

    [Fact]
    public void A_problem_on_a_part_is_drawn_in_the_error_colour_and_a_warning_in_the_warning_colour()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        TerminalScreen screen = RunSchema(file, Schema(), 80, 24).Screens[0];

        Assert.Equal(ErrorColor, screen.At("70000").Foreground);
        int row = screen.RowOf("again");
        int column = screen.Text(row).IndexOf("name", StringComparison.Ordinal);
        Assert.Equal(WarningColor, screen.Cells[row][column].Attribute.Foreground);
    }

    [Fact]
    public void With_no_schema_there_is_no_gutter_and_no_problem_mark_on_the_screen()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        TerminalScreen screen = RunSchema(file, Schema(noSchema: true), 80, 24).Screens[0];

        Assert.DoesNotContain("schema", screen.Text(22), StringComparison.Ordinal);
        Assert.Equal(" ", screen.Cells[screen.RowOf("port: 70000")][0].Grapheme);
        foreach (int row in Enumerable.Range(1, 21))
        {
            Assert.DoesNotContain("✗", screen.Text(row), StringComparison.Ordinal);
            Assert.DoesNotContain("!", screen.Text(row), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_command_line_schema_applies_to_a_document_that_names_none()
    {
        OpenedFile file = OpenSchema("{\n  \"port\": 70000\n}", ("app.schema.json", AppSchema));
        string schema = Path.Combine(Path.GetDirectoryName(file.Path)!, "app.schema.json");

        TerminalScreen screen = RunSchema(file, Schema(schemaOption: schema), 80, 24).Screens[0];

        Assert.Contains("[jsonc] schema: app ✗ 1", screen.Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void The_hint_F8_problem_appears_only_while_there_are_problems()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));
        OpenedFile clean = OpenSchema("{\n  \"port\": 1\n}", ("app.schema.json", AppSchema));

        TerminalScreen withProblems = RunSchema(file, Schema(), 200, 24).Screens[0];
        TerminalScreen withoutProblems = RunSchema(clean, Schema(), 200, 24).Screens[0];

        Assert.Contains("Enter Edit  F8 Problem", withProblems.Text(23), StringComparison.Ordinal);
        Assert.DoesNotContain("F8 Problem", withoutProblems.Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_cell_whose_value_has_a_problem_is_drawn_in_the_error_colour()
    {
        OpenedFile file = OpenSchema("[\n  {\"port\": 70000, \"name\": \"web\"},\n  {\"port\": 1, \"name\": \"db\"}\n]", ("list.schema.json", "{\"type\":\"array\",\"items\":{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"integer\",\"maximum\":65535}}}}"));
        SchemaSession schema = Schema(schemaOption: Path.Combine(Path.GetDirectoryName(file.Path)!, "list.schema.json"));

        Session session = RunSchema(file, schema, 80, 24, (_, w) => Keys(w, new Key('T')));

        TerminalScreen screen = session.Screens[^1];
        Assert.True(session.Window.Grid.Visible);
        Assert.Contains("schema: list ✗ 1", screen.Text(22), StringComparison.Ordinal);
        Assert.Equal(ErrorColor, screen.At("70000").Foreground);
        Assert.NotEqual(ErrorColor, screen.At("db").Foreground);
    }

    // ----- Detail line, F8 and the problems list -----

    [Fact]
    public void The_detail_line_shows_the_focused_parts_problem_in_place_of_its_description()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(file, Schema(), 80, 24, (_, w) => Keys(w, Key.CursorDown, Key.CursorDown));

        Assert.Equal("✗ " + PortMessage, Head(session.Screens[^1].Text(22), "✗ " + PortMessage));
    }

    [Fact]
    public void The_detail_line_counts_the_other_problems_of_the_focused_node()
    {
        OpenedFile file = OpenSchema("{\n  \"port\": 70001\n}", ("app.schema.json", "{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"integer\",\"maximum\":65535,\"multipleOf\":2}}}"));
        SchemaSession schema = Schema(schemaOption: Path.Combine(Path.GetDirectoryName(file.Path)!, "app.schema.json"));

        Session session = RunSchema(file, schema, 80, 24, (_, w) => Keys(w, Key.CursorDown, Key.CursorDown));

        string detail = session.Screens[^1].Text(22);
        Assert.StartsWith("✗ ", detail, StringComparison.Ordinal);
        Assert.Contains(" (+1)", detail, StringComparison.Ordinal);
    }

    [Fact]
    public void F8_goes_to_the_problems_in_document_order_and_wraps_with_a_message()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.F8),
            (_, w) => Keys(w, Key.F8),
            (_, w) => Keys(w, Key.F8),
            (_, w) => Keys(w, Key.F8),
            (_, w) => Keys(w, Key.F8));

        Assert.Equal("✗ " + PortMessage, Head(session.Screens[1].Text(22), "✗ " + PortMessage));
        Assert.Equal("! " + DuplicateMessage, Head(session.Screens[2].Text(22), "! " + DuplicateMessage));
        Assert.Equal("✗ " + HostMessage, Head(session.Screens[3].Text(22), "✗ " + HostMessage));
        Assert.Equal("wrapped to the first problem", Head(session.Screens[4].Text(22), "wrapped to the first problem"));
        // The wrap put the cursor on the first problem, so the next F8 goes on to the second one.
        Assert.Equal("! " + DuplicateMessage, Head(session.Screens[5].Text(22), "! " + DuplicateMessage));
    }

    [Fact]
    public void Shift_F8_goes_to_the_previous_problem_and_wraps_to_the_last_with_a_message()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.F8.WithShift),
            (_, w) => Keys(w, Key.F8.WithShift));

        Assert.Equal("wrapped to the last problem", Head(session.Screens[1].Text(22), "wrapped to the last problem"));
        Assert.Equal("! " + DuplicateMessage, Head(session.Screens[2].Text(22), "! " + DuplicateMessage));
    }

    [Fact]
    public void F8_on_a_collapsed_node_expands_its_ancestors_to_show_the_problem()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Enumerable.Repeat(Key.CursorDown, 5).ToArray()),
            (_, w) => Keys(w, Key.Space),
            (_, w) => Keys(w, Key.F8));

        TerminalScreen shown = session.Screens[^1];
        Assert.Equal("✗ " + HostMessage, Head(shown.Text(22), "✗ " + HostMessage));
        Assert.Equal(" ", shown.Cells[shown.RowOf("server")][0].Grapheme);
        Assert.Equal("✗", shown.Text(shown.RowOf("host: 5")).Substring(0, 1));
    }

    [Fact]
    public void Bang_lists_every_problem_with_its_path_and_Enter_jumps_to_the_chosen_one()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));
        string drawn = string.Empty;

        RunSchema(
            file,
            Schema(),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the problems list", IsProblemsList, v =>
                {
                    drawn = Drawn(Snap(app, v, 80, 24));
                    v.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, new Key('!'));
                list.Finish();
            });

        Assert.True(drawn.Contains("$.port  ✗ " + PortMessage, StringComparison.Ordinal), drawn);
        // The second "name" is the repeated member, which PathText numbers.
        Assert.True(drawn.Contains("$.name#2  ! " + DuplicateMessage, StringComparison.Ordinal), drawn);
        Assert.True(drawn.Contains("$.server.host  ✗ " + HostMessage, StringComparison.Ordinal), drawn);
    }

    [Fact]
    public void Bang_then_Enter_on_the_second_row_jumps_to_it_and_closes_the_list()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the problems list", IsProblemsList, v =>
                {
                    v.NewKeyDownEvent(Key.CursorDown);
                    v.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, new Key('!'));
                list.Finish();
            });

        Assert.Equal("! " + DuplicateMessage, Head(session.Screens[^1].Text(22), "! " + DuplicateMessage));
    }

    [Fact]
    public void Bang_then_Esc_closes_the_list_and_keeps_the_cursor()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the problems list", IsProblemsList, v => v.NewKeyDownEvent(Key.Esc), null);
                Keys(w, new Key('!'));
                list.Finish();
            });

        Assert.Equal(session.Screens[0].Text(22), Head(session.Screens[^1].Text(22), session.Screens[0].Text(22)));
    }

    [Fact]
    public void Bang_typed_in_the_inline_editor_goes_into_the_field_and_opens_no_list()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));
        string? text = null;

        RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.Enter),
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the problems list", IsProblemsList, v => v.NewKeyDownEvent(Key.Esc), null);
                Keys(w, new Key('!'));
                list.Finish(expectOpened: false);
                text = w.Tree.EditorText;
            });

        // The field opens with its text selected, so the typed "!" replaces it: the key reaches the field, not the list.
        Assert.Equal("!", text);
    }

    [Fact]
    public void Problems_keys_on_a_document_with_none_say_so()
    {
        OpenedFile file = OpenSchema("{\n  \"port\": 1\n}", ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.F8),
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the problems list", IsProblemsList, v => v.NewKeyDownEvent(Key.Esc), null);
                Keys(w, new Key('!'));
                list.Finish(expectOpened: false);
            });

        Assert.Equal("no problems", Head(session.Screens[1].Text(22), "no problems"));
        Assert.Equal("no problems", Head(session.Screens[2].Text(22), "no problems"));
    }

    // ----- Editing, undo and the keys' scope -----

    [Fact]
    public void Editing_a_value_to_fix_its_problem_removes_the_mark_and_updates_the_counts_and_undo_brings_it_back()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Keys(w, Enumerable.Repeat(Key.Backspace, 5).ToArray()),
            (_, w) => Type(w, "1000"),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        TerminalScreen fixedScreen = session.Screens[4];
        Assert.Contains("[jsonc] schema: app ✗ 1 ! 1", fixedScreen.Text(22), StringComparison.Ordinal);
        Assert.Equal(" ", fixedScreen.Cells[fixedScreen.RowOf("port: 1000")][0].Grapheme);

        TerminalScreen undone = session.Screens[^1];
        Assert.Contains("schema: app ✗ 2 ! 1", undone.Text(22), StringComparison.Ordinal);
        Assert.Equal("✗", undone.Cells[undone.RowOf("port: 70000")][0].Grapheme);
    }

    [Fact]
    public void Problem_keys_do_nothing_in_text_mode_where_the_keys_type_into_the_text()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", AppSchema));
        int lists = 0;

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (app, w) =>
            {
                using var list = new DialogWatch(app, "the problems list", IsProblemsList, v =>
                {
                    lists++;
                    v.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, new Key('!'), Key.F8);
                list.Finish(expectOpened: false);
            });

        Assert.Equal(0, lists);
        Assert.Contains("!", session.Window.TextView.Text, StringComparison.Ordinal);
    }

    // ----- Detail line after a change -----

    [Fact]
    public void After_a_fix_is_committed_the_detail_line_shows_the_description_and_after_undo_the_problem_again()
    {
        OpenedFile file = OpenSchema("{\n  \"$schema\": \"s.schema.json\",\n  \"port\": 70000\n}", ("s.schema.json", "{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"number\",\"maximum\":65535}}}"));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Keys(w, Enumerable.Repeat(Key.Backspace, 5).ToArray()),
            (_, w) => Type(w, "8080"),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        // The port's schema has no description: the line is the path and the kind, and the value is not on it.
        Assert.Equal("$.port  number", Head(session.Screens[4].Text(22), "$.port  number"));
        Assert.Equal("✗ 70000 is above the maximum 65535", Head(session.Screens[5].Text(22), "✗ 70000 is above the maximum 65535"));
    }

    [Fact]
    public void After_a_fix_F8_says_there_are_no_problems()
    {
        OpenedFile file = OpenSchema("{\n  \"$schema\": \"s.schema.json\",\n  \"port\": 70000\n}", ("s.schema.json", "{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"number\",\"maximum\":65535}}}"));

        Session session = RunSchema(
            file,
            Schema(),
            80,
            24,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Keys(w, Enumerable.Repeat(Key.Backspace, 5).ToArray()),
            (_, w) => Type(w, "8080"),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, Key.F8));

        Assert.Equal("no problems", Head(session.Screens[^1].Text(22), "no problems"));
    }

    // ----- Messages -----

    [Fact]
    public void A_schema_that_fails_shows_schema_failed_and_its_message_once()
    {
        OpenedFile file = OpenSchema(SchemaDoc, ("app.schema.json", "{ \"type\": "));
        string schemaUri = new Uri(Path.Combine(Path.GetDirectoryName(file.Path)!, "app.schema.json")).AbsoluteUri;

        Session session = RunSchema(
            file,
            Schema(),
            200,
            24,
            (_, w) => Keys(w, Key.CursorDown),
            (_, w) => Keys(w, Key.CursorDown, Key.Enter),
            (_, w) => Type(w, "1"),
            (_, w) => Keys(w, Key.Enter));

        Assert.Contains("schema: failed", session.Screens[0].Text(22), StringComparison.Ordinal);
        Assert.StartsWith("schema " + schemaUri + ": ", session.Screens[0].Text(22), StringComparison.Ordinal);

        // A key clears the message, and an edit that redraws the title does not bring the same message back.
        Assert.False(session.Screens[1].Text(22).StartsWith("schema ", StringComparison.Ordinal));
        Assert.Contains("schema: failed", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.False(session.Screens[^1].Text(22).StartsWith("schema ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_remote_schema_shows_schema_unavailable_and_says_it_is_not_checked()
    {
        OpenedFile file = OpenSchema("{\n  \"$schema\": \"https://example.test/app.schema.json\"\n}");

        Session session = RunSchema(file, Schema(), 120, 24);

        Assert.Contains("schema: unavailable", session.Screens[0].Text(22), StringComparison.Ordinal);
        Assert.StartsWith(
            "schema https://example.test/app.schema.json not checked: not in the cache",
            session.Screens[0].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void A_settings_problem_is_shown_on_open()
    {
        OpenedFile file = OpenSchema("{\n  \"port\": 1\n}");
        string settingsPath = Path.Combine(Path.GetDirectoryName(file.Path)!, "settings.json");
        File.WriteAllText(settingsPath, "{ \"schemas\": 1 }", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Session session = RunSchema(file, new SchemaSession(new SchemaOptions(), CfgeditSettings.Load(settingsPath)), 200, 24);

        Assert.Contains("schemas must be an array", session.Screens[0].Text(22), StringComparison.Ordinal);
    }

    // ----- Helpers -----

    // No cache: the sources are the embedded and the local files only, so no test reads the user's schema cache.
    private static SchemaSession Schema(string? schemaOption = null, bool noSchema = false) =>
        new(new SchemaOptions(schemaOption, noSchema), CfgeditSettings.Defaults(), SchemaSession.DefaultSources(null));

    /// <summary>Runs the window with a schema session, as the host does. The steps and the screens are as for <see cref="Run"/>.</summary>
    private static Session RunSchema(OpenedFile file, SchemaSession schema, int width, int height, params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, schema: schema);
        host.Window = window;
        return Drive(app, window, width, height, steps);
    }

    private static bool IsProblemsList(View view) => view is ProblemsDialog;

    /// <summary>A document named config.json in a new folder, with the given files beside it. The folder is removed with the test.</summary>
    private OpenedFile OpenSchema(string text, params (string Name, string Text)[] beside)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cfg-schema-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        foreach ((string name, string content) in beside)
        {
            File.WriteAllText(Path.Combine(dir, name), content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        string path = Path.Combine(dir, "config.json");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new OpenedFile(path, DocumentFile.Open(path, Formats.ForPath("config.json")!));
    }
}
