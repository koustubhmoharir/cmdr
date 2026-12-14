using System.Text;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The value helps of the schema (S3): the value choice list (Enter on a scalar with allowed values), Ctrl+Space suggestions in the inline field,
/// the live warning while typing, F1 help, the description on the detail line, and the hints that announce them. The schema
/// and the document are written beside each other in a temp folder.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string ValueSchemaName = "value.schema.json";

    // The rows of the tree for ValueDocument, in order: 0 $, 1 mode, 2 level, 3 port, 4 name, 5 note, 6 list, 7 list[0], 8 items.
    private const string ValueSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "required": ["mode"],
          "properties": {
            "mode": { "description": "How it runs. Pick one.", "enum": ["fast", "slow", "auto"],
              "enumDescriptions": ["Quick.", "Careful.", "Chooses for you."] },
            "level": { "description": "A level.", "enum": [1, "a", null] },
            "port": { "description": "The port. It is listed in the file.", "type": "integer", "minimum": 1, "maximum": 65535,
              "default": 8080, "examples": [80, 443] },
            "name": { "description": "The name.", "type": "string", "default": "web", "examples": ["web", "api"] },
            "note": { "type": "string" },
            "list": { "type": "array", "items": { "description": "One entry.", "enum": ["one", "two", "three"] } },
            "items": { "type": "array", "items": { "type": "object", "properties": {
              "mode": { "enum": ["fast", "slow"] }, "port": { "type": "integer" } } } },
            "old": { "description": "Old.", "type": "string", "deprecated": true },
            "id": { "description": "The id.", "type": "string", "readOnly": true }
          }
        }
        """;

    private const string ValueDocument = """
        {
          "mode": "slow",
          "level": "a",
          "port": 8000,
          "name": "x",
          "note": "hi",
          "list": ["one"],
          "items": [{ "mode": "fast", "port": 1 }, { "mode": "slow", "port": 2 }]
        }
        """;

    private const int ModeRow = 1;
    private const int LevelRow = 2;
    private const int PortRow = 3;
    private const int NameRow = 4;
    private const int NoteRow = 5;
    private const int ListValueRow = 6;
    private const int ListItemRow = 7;
    private const int ItemsRow = 8;

    // The detail line and the hints line of a 24-row screen.
    private const int DetailLineRow = 22;
    private const int HintsLineRow = 23;

    private static readonly TimeSpan Debounce = MainWindow.LiveCheckDelay;

    private OpenedFile OpenValues(string text) => OpenSchema(text, (ValueSchemaName, ValueSchema));

    private static SchemaSession ValueSession(OpenedFile file) => Schema(schemaOption: SchemaPathOf(file));

    private static string SchemaPathOf(OpenedFile file) => Path.Combine(Path.GetDirectoryName(file.Path)!, ValueSchemaName);

    // The controller's document: the tree's is not refreshed while the table is shown, so it can lag behind an edit made in the table.
    private static string ValueText(Session session) => Encoding.UTF8.GetString(session.Window.Controller.Document.Source.Encode());

    /// <summary>Runs a window with a schema session and a fake scheduler, as <see cref="RunSchema"/> does, with the scheduler given.</summary>
    private static Session RunValuesNested(
        OpenedFile file,
        SchemaSession schema,
        Func<TimeSpan, Action, Action> schedule,
        int width,
        int height,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        using var window = new MainWindow(file, host: null, schedule, schema: schema, hostName: HostName);
        return Drive(app, window, width, height, steps);
    }

    private static Session RunValues(
        OpenedFile file,
        SchemaSession schema,
        Func<TimeSpan, Action, Action> schedule,
        int width,
        int height,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, schedule, schema: schema);
        host.Window = window;
        return Drive(app, window, width, height, steps);
    }

    /// <summary>The timers the window schedules through its scheduler: a check runs when the test fires its delay, and never on its own.</summary>
    private sealed class PendingTimers
    {
        private readonly List<(TimeSpan Delay, Action Action)> _pending = [];

        public Func<TimeSpan, Action, Action> Schedule => (delay, action) =>
        {
            var entry = (delay, action);
            _pending.Add(entry);
            return () => _pending.Remove(entry);
        };

        /// <summary>Runs the pending actions with a delay, once each.</summary>
        public void Fire(TimeSpan delay)
        {
            foreach ((TimeSpan due, Action action) in _pending.Where(entry => entry.Delay == delay).ToList())
            {
                _pending.Remove((due, action));
                action();
            }
        }

        public int Count(TimeSpan delay) => _pending.Count(entry => entry.Delay == delay);
    }

    private static void Down(MainWindow window, int rows)
    {
        for (int i = 0; i < rows; i++)
        {
            Keys(window, Key.CursorDown);
        }
    }

    /// <summary>
    /// Moves the cursor to a row of the tree, from the root, onto its value part: a member's first part is its key, and Enter there would edit
    /// the key. The root and an array item (its index is its only part) stay on their first part.
    /// </summary>
    private static void GoTo(MainWindow window, int row)
    {
        Keys(window, Key.Home);
        Down(window, row);
        if (row > 0 && row != ListItemRow)
        {
            Keys(window, Key.CursorRight);
        }
    }

    private static void EraseField(MainWindow window, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Keys(window, Key.Backspace);
        }
    }

    // A dialog's rows as drawn, for the list dialogs; the screen is the dialog's own.
    private static string Lines(TerminalScreen screen) => string.Join("\n", Enumerable.Range(0, screen.Cells.Count).Select(screen.Text));

    // For a watch that reads a list dialog without choosing from it: records the drawn rows, then closes the dialog with Esc.
    private static void AddAndClose(IApplication app, View view, List<string> into)
    {
        into.Add(Lines(TerminalHarness.Snapshot(app, view, 80, 24)));
        view.NewKeyDownEvent(Key.Esc);
    }

    // ----- Value choice list -----

    [Fact]
    public void Enter_on_an_enum_lists_each_value_with_its_description_and_the_current_one_selected_then_edit_as_text()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;
        TerminalScreen? onFast = null;
        TerminalScreen? onAuto = null;
        int? selected = null;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        selected = ((ListRowsDialog)view).List.SelectedItem;
                        view.NewKeyDownEvent(Key.CursorUp);
                        onFast = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.CursorDown);
                        view.NewKeyDownEvent(Key.CursorDown);
                        onAuto = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, ModeRow);
                Keys(w, Key.Enter);
                list.Finish();
            });

        // The rows are the values; each value's description is in the detail pane when its row is the highlighted one.
        Assert.NotNull(shown);
        Assert.NotNull(onFast);
        Assert.NotNull(onAuto);
        Assert.Equal(1, selected);
        string drawn = Lines(shown);
        Assert.Contains("slow", drawn, StringComparison.Ordinal);
        Assert.Contains("Careful.", drawn, StringComparison.Ordinal);
        Assert.Contains("fast", Lines(onFast), StringComparison.Ordinal);
        Assert.Contains("Quick.", Lines(onFast), StringComparison.Ordinal);
        Assert.Contains("auto", Lines(onAuto), StringComparison.Ordinal);
        Assert.Contains("Chooses for you.", Lines(onAuto), StringComparison.Ordinal);
        Assert.Contains("Edit as text…", drawn, StringComparison.Ordinal);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void Choosing_a_value_commits_it_as_one_edit_with_the_file_text_exact()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        ((ListRowsDialog)view).List.SelectedItem = 2;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                GoTo(w, ModeRow);
                Keys(w, Key.Enter);
                list.Finish();
            });

        // The top-level mode only: items[1] has "mode": "slow" too, and it is not the one chosen.
        Assert.Equal(ValueDocument.Replace("\"mode\": \"slow\",\n  \"level\"", "\"mode\": \"auto\",\n  \"level\"", StringComparison.Ordinal), ValueText(session));
        Assert.False(session.Window.Tree.IsEditing);
    }

    [Fact]
    public void Esc_in_the_value_list_commits_nothing()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        ((ListRowsDialog)view).List.SelectedItem = 0;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, ModeRow);
                Keys(w, Key.Enter);
                list.Finish();
            });

        Assert.Equal(ValueDocument, ValueText(session));
        Assert.False(session.Window.Tree.IsEditing);
    }

    [Fact]
    public void Edit_as_text_opens_the_inline_editor_with_the_value_and_changes_nothing()
    {
        OpenedFile file = OpenValues(ValueDocument);
        string? editorText = null;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        ((ListRowsDialog)view).List.SelectedItem = 3;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                GoTo(w, ModeRow);
                Keys(w, Key.Enter);
                list.Finish();
            },
            (_, w) => editorText = w.Tree.EditorText);

        Assert.Equal("slow", editorText);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void Choosing_a_value_of_another_kind_changes_the_type_in_the_same_way()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        // level is enum [1, "a", null]: the third row is null.
                        ((ListRowsDialog)view).List.SelectedItem = 2;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                GoTo(w, LevelRow);
                Keys(w, Key.Enter);
                list.Finish();
            });

        Assert.Equal(ValueDocument.Replace("\"level\": \"a\"", "\"level\": null", StringComparison.Ordinal), ValueText(session));
    }

    [Fact]
    public void Choosing_a_number_of_a_string_value_changes_it_to_a_number()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        ((ListRowsDialog)view).List.SelectedItem = 0;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                GoTo(w, LevelRow);
                Keys(w, Key.Enter);
                list.Finish();
            });

        Assert.Equal(ValueDocument.Replace("\"level\": \"a\"", "\"level\": 1", StringComparison.Ordinal), ValueText(session));
    }

    [Fact]
    public void In_a_table_a_cell_with_allowed_values_opens_the_value_list_and_choosing_commits_the_cell()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        ((ListRowsDialog)view).List.SelectedItem = 1;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                GoTo(w, ListValueRow);
                Keys(w, new Key('T'), Key.Enter);
                list.Finish();
            });

        Assert.NotNull(shown);
        Assert.Contains("one", Lines(shown), StringComparison.Ordinal);
        Assert.Contains("two", Lines(shown), StringComparison.Ordinal);
        Assert.Equal(ValueDocument.Replace("\"list\": [\"one\"]", "\"list\": [\"two\"]", StringComparison.Ordinal), ValueText(session));
    }

    // ----- Ctrl+Space suggestions -----

    [Fact]
    public void Ctrl_Space_lists_the_examples_and_the_default_and_choosing_fills_the_field_without_committing()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;
        string? fieldAfterChoice = null;
        bool editingAfterChoice = false;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.Enter);
            },
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the suggestions",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        // port: 80, 443, then the default 8080, marked.
                        ((ListRowsDialog)view).List.SelectedItem = 1;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Space.WithCtrl);
                list.Finish();
                fieldAfterChoice = w.Tree.EditorText;
                editingAfterChoice = w.Tree.IsEditing;
            });

        Assert.NotNull(shown);
        string drawn = Lines(shown);
        Assert.Contains("80", drawn, StringComparison.Ordinal);
        Assert.Contains("443", drawn, StringComparison.Ordinal);
        Assert.Contains("8080 (default)", drawn, StringComparison.Ordinal);
        Assert.Equal("443", fieldAfterChoice);
        Assert.True(editingAfterChoice);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void Ctrl_Space_unquotes_a_string_suggestion_and_marks_the_default()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;
        string? field = null;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                GoTo(w, NameRow);
                Keys(w, Key.Enter);
            },
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the suggestions",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        ((ListRowsDialog)view).List.SelectedItem = 1;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Space.WithCtrl);
                list.Finish();
                field = w.Tree.EditorText;
            });

        Assert.NotNull(shown);
        Assert.Contains("web (default)", Lines(shown), StringComparison.Ordinal);
        Assert.Equal("api", field);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void Ctrl_Space_with_nothing_to_suggest_says_so_and_leaves_the_field_unchanged()
    {
        OpenedFile file = OpenValues(ValueDocument);
        string? field = null;
        bool editing = false;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                GoTo(w, NoteRow);
                Keys(w, Key.Enter);
            },
            (_, w) => Keys(w, Key.Space.WithCtrl),
            (_, w) =>
            {
                field = w.Tree.EditorText;
                editing = w.Tree.IsEditing;
            });

        Assert.Equal("hi", field);
        Assert.True(editing);
        Assert.Equal("no suggestions", Head(session.Screens[^1].Text(DetailLineRow), "no suggestions"));
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void In_a_table_Ctrl_Space_lists_the_cells_allowed_values_and_choosing_fills_the_field_without_committing()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;
        string? field = null;
        bool editing = false;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the value list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        // Edit as text… is the last row of the value list: it opens the cell's inline field.
                        ((ListRowsDialog)view).List.SelectedItem = 3;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                GoTo(w, ListValueRow);
                Keys(w, new Key('T'), Key.Enter);
                list.Finish();
            },
            (app, w) =>
            {
                using var suggestions = new DialogWatch(
                    app,
                    "the suggestions",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        ((ListRowsDialog)view).List.SelectedItem = 2;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Space.WithCtrl);
                suggestions.Finish();
                field = w.Grid.EditorText;
                editing = w.Grid.IsEditing;
            });

        Assert.NotNull(shown);
        string drawn = Lines(shown);
        Assert.Contains("one", drawn, StringComparison.Ordinal);
        Assert.Contains("two", drawn, StringComparison.Ordinal);
        Assert.Contains("three", drawn, StringComparison.Ordinal);
        Assert.Equal("three", field);
        Assert.True(editing);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void The_inline_editor_hints_offer_Ctrl_Space_only_on_a_value_with_suggestions()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            200,
            24,
            (app, w) =>
            {
                GoTo(w, NameRow);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                Keys(w, Key.Esc);
                GoTo(w, NoteRow);
                Keys(w, Key.Enter);
            });

        Assert.Contains("^Space Suggest", session.Screens[1].Text(HintsLineRow), StringComparison.Ordinal);
        Assert.DoesNotContain("^Space Suggest", session.Screens[2].Text(HintsLineRow), StringComparison.Ordinal);
    }

    // ----- The live warning -----

    [Fact]
    public void A_typed_value_the_schema_rejects_shows_a_warning_after_the_debounce_and_changes_nothing()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            ValueSession(file),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "70000");
            },
            (_, w) => timers.Fire(Debounce));

        // The check ran once, for the last keystroke's text, and nothing else was scheduled.
        Assert.Equal(0, timers.Count(Debounce));
        string detail = session.Screens[^1].Text(DetailLineRow).TrimEnd();
        Assert.StartsWith("! ", detail, StringComparison.Ordinal);
        Assert.Contains("65535", detail, StringComparison.Ordinal);
        Assert.Equal(ValueDocument, ValueText(session));

        // The counts on the detail line's right part are the document's: the typed value is not in them.
        Assert.Contains("schema:", session.Screens[^1].Text(DetailLineRow), StringComparison.Ordinal);
        Assert.True(session.Window.Tree.IsEditing);
    }

    [Fact]
    public void A_typed_value_the_schema_accepts_clears_the_warning()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            ValueSession(file),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "70000");
            },
            (_, w) => timers.Fire(Debounce),
            (_, w) =>
            {
                EraseField(w, 5);
                Type(w, "8080");
            },
            (_, w) => timers.Fire(Debounce));

        Assert.False(session.Screens[^1].Text(DetailLineRow).StartsWith("! ", StringComparison.Ordinal));
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void A_text_that_does_not_parse_shows_the_parse_error_and_not_the_schema_warning()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            ValueSession(file),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "80x");
            },
            (_, w) => timers.Fire(Debounce));

        string detail = session.Screens[^1].Text(DetailLineRow).TrimEnd();
        Assert.False(detail.StartsWith("! ", StringComparison.Ordinal), detail);
        Assert.NotEqual(string.Empty, detail);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void Enter_still_commits_a_value_the_schema_warns_about()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            ValueSession(file),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "70000");
            },
            (_, w) => timers.Fire(Debounce),
            (_, w) => Keys(w, Key.Enter));

        Assert.Equal(ValueDocument.Replace("\"port\": 8000", "\"port\": 70000", StringComparison.Ordinal), ValueText(session));
    }

    [Fact]
    public void Closing_the_field_cancels_a_pending_check()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var timers = new PendingTimers();

        RunValues(
            file,
            ValueSession(file),
            timers.Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 4);
                Type(w, "70000");
            },
            (_, w) => Keys(w, Key.Esc));

        Assert.Equal(0, timers.Count(Debounce));
    }

    // ----- F1 help -----

    [Fact]
    public void F1_on_a_property_shows_its_description_type_defaults_examples_and_constraints()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;
        string? title = null;

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        title = ((HelpDialog)view).Title;
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, PortRow);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.Equal("$.port", title);
        Assert.NotNull(shown);
        string drawn = Lines(shown);
        Assert.Contains("The port. It is listed in the file.", drawn, StringComparison.Ordinal);
        Assert.Contains("Type: integer", drawn, StringComparison.Ordinal);
        Assert.Contains("Default: 8080", drawn, StringComparison.Ordinal);
        Assert.Contains("Examples: 80, 443", drawn, StringComparison.Ordinal);
        Assert.Contains("Constraints: 1–65535", drawn, StringComparison.Ordinal);
        Assert.Equal(ValueDocument, ValueText(session));
    }

    [Fact]
    public void F1_on_an_enum_lists_the_allowed_values_with_their_descriptions_and_the_required_flag()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                // On the key, not the value: the value "slow" has a description of its own, which F1 on the value shows instead.
                GoTo(w, ModeRow);
                Keys(w, Key.CursorLeft, Key.F1);
                help.Finish();
            });

        Assert.NotNull(shown);
        string drawn = Lines(shown);
        Assert.Contains("Allowed values:", drawn, StringComparison.Ordinal);
        Assert.Contains("  fast  Quick.", drawn, StringComparison.Ordinal);
        Assert.Contains("  slow  Careful.", drawn, StringComparison.Ordinal);
        Assert.Contains("  auto  Chooses for you.", drawn, StringComparison.Ordinal);
        Assert.Contains("Required.", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void F1_on_a_deprecated_and_a_read_only_property_says_so()
    {
        OpenedFile file = OpenValues("{ \"mode\": \"fast\", \"old\": \"x\", \"id\": \"y\" }\n");
        var shownText = new List<string>();

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => AddAndClose(app, view, shownText), null);
                GoTo(w, 2);
                Keys(w, Key.F1);
                help.Finish();
            },
            (app, w) =>
            {
                using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => AddAndClose(app, view, shownText), null);
                GoTo(w, 3);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.Contains("Deprecated.", shownText[0], StringComparison.Ordinal);
        Assert.Contains("Read-only.", shownText[1], StringComparison.Ordinal);
    }

    [Fact]
    public void F1_on_an_array_item_shows_the_help_of_the_item()
    {
        OpenedFile file = OpenValues(ValueDocument);
        string? title = null;
        TerminalScreen? shown = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        title = ((HelpDialog)view).Title;
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, ListItemRow);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.Equal("$.list[0]", title);
        Assert.NotNull(shown);
        Assert.Contains("One entry.", Lines(shown), StringComparison.Ordinal);
        Assert.Contains("Allowed values:", Lines(shown), StringComparison.Ordinal);
    }

    [Fact]
    public void F1_on_the_root_marker_shows_the_root_help()
    {
        OpenedFile file = OpenValues(ValueDocument);
        string? title = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        title = ((HelpDialog)view).Title;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, 0);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.Equal("$", title);
    }

    [Fact]
    public void F1_in_a_table_shows_the_help_of_the_focused_cell()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, ListValueRow);
                Keys(w, new Key('T'), Key.F1);
                help.Finish();
            });

        Assert.NotNull(shown);
        Assert.Contains("One entry.", Lines(shown), StringComparison.Ordinal);
    }

    [Fact]
    public void F1_without_a_schema_says_no_schema()
    {
        OpenedFile file = Open("config.json", ValueDocument);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) =>
            {
                GoTo(w, PortRow);
                Keys(w, Key.F1);
            });

        Assert.Equal("no schema", Head(session.Screens[^1].Text(DetailLineRow), "no schema"));
    }

    [Fact]
    public void F1_on_a_place_the_schema_says_nothing_about_says_so()
    {
        OpenedFile file = OpenValues("{ \"mode\": \"fast\", \"unknown\": 1 }\n");

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, 2);
                Keys(w, Key.F1);
            });

        Assert.Equal("the schema says nothing about this", Head(session.Screens[^1].Text(DetailLineRow), "the schema says nothing about this"));
    }

    // ----- The detail line's description -----

    [Fact]
    public void The_detail_line_is_the_path_kind_and_the_whole_description_with_no_value()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (_, w) => GoTo(w, PortRow));

        Assert.Equal("$.port  number — The port. It is listed in the file.", Head(session.Screens[^1].Text(DetailLineRow), "$.port  number — The port. It is listed in the file."));
    }

    [Fact]
    public void The_detail_line_cuts_the_description_with_an_ellipsis_when_the_line_is_too_long()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValuesNested(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            30,
            24,
            (_, w) => GoTo(w, PortRow));

        // Thirty columns: the path, the kind and the dash take 17, and the 12 columns after them hold the description's first 12 and the ellipsis.
        Assert.Equal("$.port  number — The port. It…", Head(session.Screens[^1].Text(DetailLineRow), "$.port  number — The port. It…"));
    }

    [Fact]
    public void The_detail_line_of_an_allowed_value_with_a_description_is_that_value_s_description()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (_, w) => GoTo(w, ModeRow));

        // The mode is "slow": its own description, not the property's.
        Assert.Equal("$.mode  string — Careful.", Head(session.Screens[^1].Text(DetailLineRow), "$.mode  string — Careful."));
    }

    [Fact]
    public void The_detail_line_of_a_value_with_no_description_of_its_own_is_the_property_s_description()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (_, w) => GoTo(w, LevelRow));

        // The level is "a", which its enum does not describe: the property's description is shown.
        Assert.Equal("$.level  string — A level.", Head(session.Screens[^1].Text(DetailLineRow), "$.level  string — A level."));
    }

    [Fact]
    public void F1_on_an_allowed_value_with_a_description_shows_the_value_and_then_its_description()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;
        string? title = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        title = ((HelpDialog)view).Title;
                        shown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, ModeRow);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.Equal("$.mode", title);
        Assert.NotNull(shown);
        // The value as the tree shows it, a blank row, then the value's description; the property's own description is not shown. The
        // description's row is found first: the tree behind the dialog also shows "slow".
        int description = shown.RowOf("Careful.");
        Assert.Equal("slow", shown.Text(description - 2).Trim('│', '┃', ' '));
        Assert.Equal(string.Empty, shown.Text(description - 1).Trim('│', '┃', ' '));
        Assert.DoesNotContain("How it runs", Lines(shown), StringComparison.Ordinal);
    }

    // ----- Hints -----

    [Fact]
    public void The_tree_hints_offer_F1_help_while_the_schema_is_ready_and_not_without_one()
    {
        OpenedFile file = OpenValues(ValueDocument);
        OpenedFile plain = Open("config.json", ValueDocument);

        Session withSchema = RunValues(file, ValueSession(file), new PendingTimers().Schedule, 200, 24);
        Session without = Run(plain, 200, 24, null);

        Assert.Contains("F1 Help", withSchema.Screens[0].Text(HintsLineRow), StringComparison.Ordinal);
        Assert.DoesNotContain("F1 Help", without.Screens[0].Text(HintsLineRow), StringComparison.Ordinal);
    }

    // The cmdr group's name is a $ref with its description beside it: legacy draft-07 ignores that for validation, but the detail line shows it.
    [Fact]
    public void The_detail_line_of_a_cmdr_name_key_shows_the_description_beside_its_ref()
    {
        const string cmdrDocument = """
            {
              "$schema": "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json",
              "groups": [ { "name": "g" } ]
            }
            """;
        OpenedFile file = OpenSchema(cmdrDocument);

        Session session = RunValues(
            file,
            Schema(),
            new PendingTimers().Schedule,
            160,
            24,
            (_, w) => GoTo(w, 4));

        Assert.Contains(
            "— The display name. Required; it must not be blank. Must be unique among its siblings (case-insensitive).",
            session.Screens[^1].Text(DetailLineRow),
            StringComparison.Ordinal);
    }
}
