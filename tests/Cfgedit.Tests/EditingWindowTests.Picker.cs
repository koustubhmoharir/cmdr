using System.Text;
using System.Text.Json;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// The schema picker (Ctrl+K), as the user drives it: its rows, the choices that store the pick (None, Automatic, a file, a URL), the file dialog
/// and the URL prompt, the question about writing the reference into the file (No by default; Yes is one undoable edit), a settings file that cannot
/// be written, Ctrl+K in an open field, and the tree's hint. Each test works on temp files; the user's settings file is never read.
/// </summary>
public sealed partial class EditingWindowTests
{
    // The schema of the picker tests: "a" is a string, "port" a number at most 65535.
    private const string PickerSchema =
        "{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"integer\",\"maximum\":65535},\"a\":{\"type\":\"string\"}}}";

    private const string PickerDoc = "{\n  \"$schema\": \"app.schema.json\",\n  \"port\": 70000\n}";
    private const string PlainDoc = "{\n  \"name\": \"web\"\n}";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    // The catalog of the picker tests: two entries, the first matching config.json and naming a schema beside it.
    private static readonly string CatalogJson = """
        { "schemas": [
          { "name": "App config", "description": "Settings of the app", "fileMatch": ["config.json"], "url": "app.schema.json" },
          { "name": "Other", "description": "Another format", "fileMatch": ["*.other"], "url": "other.schema.json" }
        ] }
        """;

    // The settings file beside the document: <folder>/settings.json.
    private static string SettingsBeside(OpenedFile file) => Path.Combine(Path.GetDirectoryName(file.Path)!, "settings.json");

    private static SchemaSession PickerSession(string settingsPath) => new(new SchemaOptions(), CfgeditSettings.Load(settingsPath));

    private static string Quoted(string text) => JsonSerializer.Serialize(text);

    private static void Write(string path, string text) => File.WriteAllText(path, text, Utf8NoBom);

    // Matches the picker while it is open. The picker is answered by the watch that runs inside it.
    private static Func<View, bool> IsPicker => view => view is SchemaPickDialog;

    [Fact]
    public void The_picker_lists_automatic_from_the_reference_the_fixed_rows_and_the_catalog_entries_with_their_descriptions()
    {
        OpenedFile file = OpenSchema(PickerDoc, ("app.schema.json", PickerSchema), ("catalog.json", CatalogJson));
        Write(SettingsBeside(file), "{ \"catalogs\": [" + Quoted(Path.Combine(Path.GetDirectoryName(file.Path)!, "catalog.json")) + "] }");
        string[] rows = [];
        TerminalScreen? shown = null;

        RunSchema(
            file,
            PickerSession(SettingsBeside(file)),
            80,
            24,
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    rows = ((SchemaPickDialog)view).VisibleTexts.ToArray();
                    shown = TerminalHarness.Snapshot(app, view, 80, 24);
                    view.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
            });

        Assert.Equal(
            new[]
            {
                "Automatic — app (from $schema)",
                "None",
                "Choose file…",
                "App config — Settings of the app",
                "Other — Another format",
                "URL…",
            },
            rows);
        Assert.Contains("URL…", Drawn(shown!), StringComparison.Ordinal);
    }

    [Fact]
    public void Automatic_says_none_found_and_the_picker_starts_on_the_file_s_current_pick()
    {
        OpenedFile file = OpenSchema(PlainDoc);
        Write(SettingsBeside(file), "{ \"schemas\": [{ \"file\": " + Quoted(file.Path) + ", \"schema\": null }] }");
        string? first = null;
        int? selected = null;

        RunSchema(
            file,
            PickerSession(SettingsBeside(file)),
            80,
            24,
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    first = ((SchemaPickDialog)view).VisibleTexts[0];
                    selected = ((SchemaPickDialog)view).List.SelectedItem;
                    view.NewKeyDownEvent(Key.Esc);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
            });

        Assert.Equal("Automatic — (none found)", first);
        Assert.Equal(1, selected);
    }

    [Fact]
    public void Choosing_None_writes_the_pick_and_removes_the_marks()
    {
        OpenedFile file = OpenSchema(PickerDoc, ("app.schema.json", PickerSchema));
        string settings = SettingsBeside(file);

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    view.NewKeyDownEvent(Key.CursorDown);
                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
            });

        string expected = "{\n"
            + "  \"$schema\": \"" + CfgeditSettings.SchemaId + "\",\n"
            + "  \"schemas\": [\n"
            + "    {\n"
            + $"      \"file\": {Quoted(file.Path)},\n"
            + "      \"schema\": null\n"
            + "    }\n"
            + "  ]\n"
            + "}\n";
        Assert.Equal(expected, File.ReadAllText(settings));
        TerminalScreen screen = session.Screens[^1];
        Assert.DoesNotContain("schema:", screen.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("✗", Drawn(screen), StringComparison.Ordinal);
        Assert.Contains("no schema", Drawn(screen), StringComparison.Ordinal);
    }

    [Fact]
    public void Automatic_removes_the_pick_and_the_file_follows_its_reference_again()
    {
        OpenedFile file = OpenSchema(PickerDoc, ("app.schema.json", PickerSchema));
        string settings = SettingsBeside(file);
        Write(settings, "{ \"schemas\": [{ \"file\": " + Quoted(file.Path) + ", \"schema\": null }] }");

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    // The list starts on None (the pick); Automatic is the row above it.
                    view.NewKeyDownEvent(Key.CursorUp);
                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
            });

        Assert.Null(CfgeditSettings.Load(settings).PickFor(file.Path));
        Assert.Contains("schema: app", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Choose_file_opens_the_file_dialog_in_the_document_s_folder_and_the_chosen_schema_is_stored_after_the_No_answer()
    {
        OpenedFile file = OpenSchema(PlainDoc, ("other.schema.json", PickerSchema));
        string folder = Path.GetDirectoryName(file.Path)!;
        string schema = Path.Combine(folder, "other.schema.json");
        string settings = SettingsBeside(file);
        string? dialogFolder = null;

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "the file dialog", view => view is OpenDialog, view =>
                {
                    var open = (OpenDialog)view;
                    dialogFolder = open.Path;
                    open.Path = schema;
                    open.NewKeyDownEvent(Key.Enter);
                }, null);
                using var question = new DialogWatch(app, "the reference question", IsDialogTitled("Schema reference"), null, "No");
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    view.NewKeyDownEvent(Key.CursorDown);
                    view.NewKeyDownEvent(Key.CursorDown);
                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
                dialog.Finish();
                question.Finish();
            });

        Assert.Equal(folder, dialogFolder?.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Equal(schema, CfgeditSettings.Load(settings).PickFor(file.Path)?.Schema);
        Assert.Equal(PlainDoc, session.Window.Controller.Document.Source.Text);
        Assert.Contains("schema: other", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void The_URL_prompt_keeps_an_invalid_entry_open_with_its_error_and_then_stores_a_valid_one()
    {
        OpenedFile file = OpenSchema(PlainDoc);
        string settings = SettingsBeside(file);
        string? error = null;

        RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the URL prompt", view => view is TextPromptDialog, view =>
                {
                    var dialog = (TextPromptDialog)view;
                    dialog.Field.Text = "http://";
                    PressButton(dialog, "OK");
                    error = dialog.ErrorText;
                    dialog.Field.Text = "https://example.test/app.schema.json";
                    PressButton(dialog, "OK");
                }, null);
                using var question = new DialogWatch(app, "the reference question", IsDialogTitled("Schema reference"), null, "No");
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    foreach (char letter in "URL")
                    {
                        view.NewKeyDownEvent(new Key(letter));
                    }

                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
                prompt.Finish();
                question.Finish();
            });

        Assert.False(string.IsNullOrEmpty(error));
        Assert.Contains("http://", error, StringComparison.Ordinal);
        Assert.Equal("https://example.test/app.schema.json", CfgeditSettings.Load(settings).PickFor(file.Path)?.Schema);
    }

    [Fact]
    public void Writing_the_reference_on_Yes_inserts_schema_first_as_one_undo_step_and_removes_the_pick()
    {
        OpenedFile file = OpenSchema(PlainDoc);
        string settings = SettingsBeside(file);
        var asked = new List<string>();

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the URL prompt", view => view is TextPromptDialog, view =>
                {
                    ((TextPromptDialog)view).Field.Text = "schemas/app.schema.json";
                    PressButton(view, "OK");
                }, null);
                using var question = new DialogWatch(app, "the reference question", IsDialogTitled("Schema reference"), view =>
                {
                    asked.Add(((Dialog<int>)view).Title);
                    PressButton(view, "Yes");
                }, null);
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    foreach (char letter in "URL")
                    {
                        view.NewKeyDownEvent(new Key(letter));
                    }

                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
                prompt.Finish();
                question.Finish();
            },
            (_, w) => Assert.Equal("{\n  \"$schema\": \"schemas/app.schema.json\",\n  \"name\": \"web\"\n}", w.Controller.Document.Source.Text),
            (_, w) => Keys(w, Key.Z.WithCtrl),
            (_, w) => Assert.Equal(PlainDoc, w.Controller.Document.Source.Text));

        Assert.Equal(new[] { "Schema reference" }, asked);
        Assert.Null(CfgeditSettings.Load(settings).PickFor(file.Path));
        Assert.Contains(Path.Combine(Path.GetDirectoryName(file.Path)!, "schemas", "app.schema.json"), CfgeditSettings.Load(settings).RecentSchemas);
        Assert.Equal(PlainDoc, session.Window.Controller.Document.Source.Text);
    }

    [Fact]
    public void The_reference_question_defaults_to_No_so_Enter_keeps_the_document_and_stores_the_pick()
    {
        OpenedFile file = OpenSchema(PlainDoc);
        string settings = SettingsBeside(file);

        Session session = RunSchema(
            file,
            PickerSession(settings),
            80,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the URL prompt", view => view is TextPromptDialog, view =>
                {
                    ((TextPromptDialog)view).Field.Text = "schemas/app.schema.json";
                    PressButton(view, "OK");
                }, null);
                using var question = new DialogWatch(app, "the reference question", IsDialogTitled("Schema reference"), view => view.NewKeyDownEvent(Key.Enter), null);
                using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                {
                    foreach (char letter in "URL")
                    {
                        view.NewKeyDownEvent(new Key(letter));
                    }

                    view.NewKeyDownEvent(Key.Enter);
                }, null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
                prompt.Finish();
                question.Finish();
            });

        Assert.Equal(PlainDoc, session.Window.Controller.Document.Source.Text);
        Assert.NotNull(CfgeditSettings.Load(settings).PickFor(file.Path));
    }

    [SkippableFact]
    public void A_settings_file_that_cannot_be_written_says_the_choice_is_for_this_session_only_and_still_applies()
    {
        Skip.IfNot(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The read-only modes are Unix modes.");
        string folder = Path.Combine(Path.GetTempPath(), $"cfgedit-settings-ro-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string settings = Path.Combine(folder, "settings.json");
        try
        {
            Write(settings, "{}\n");
            File.SetUnixFileMode(settings, UnixFileMode.UserRead);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Skip.If(CanWriteReadOnlyFile(settings), "This process can write read-only files (it runs as root).");

            OpenedFile file = OpenSchema(PickerDoc, ("app.schema.json", PickerSchema));
            Session session = RunSchema(
                file,
                PickerSession(settings),
                80,
                24,
                (app, w) =>
                {
                    using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
                    {
                        view.NewKeyDownEvent(Key.CursorDown);
                        view.NewKeyDownEvent(Key.Enter);
                    }, null);
                    Keys(w, Key.K.WithCtrl);
                    picker.Finish();
                });

            TerminalScreen screen = session.Screens[^1];
            Assert.Contains("not kept in the settings, for this session only", Drawn(screen), StringComparison.Ordinal);
            Assert.DoesNotContain("schema:", screen.Text(0), StringComparison.Ordinal);
            Assert.Equal("{}\n", File.ReadAllText(settings));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(settings, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Directory.Delete(folder, recursive: true);
        }
    }

    // Whether a write to a read-only file succeeds, which only root can do.
    private static bool CanWriteReadOnlyFile(string path)
    {
        try
        {
            using (File.Open(path, FileMode.Append, FileAccess.Write))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    [Fact]
    public void Ctrl_K_in_an_open_field_does_nothing_and_the_field_keeps_its_text()
    {
        OpenedFile file = OpenSchema(PlainDoc);
        string? text = null;

        RunSchema(
            file,
            PickerSession(SettingsBeside(file)),
            80,
            24,
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, null, null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter);
            },
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, null, null);
                Keys(w, Key.Home, Key.K.WithCtrl);
                text = EditorOf(w).Text;
                picker.Finish(expectOpened: false);
            });

        Assert.Equal("web", text);
    }

    [Fact]
    public void The_tree_hints_name_Ctrl_K_as_the_schema_picker()
    {
        OpenedFile file = OpenSchema(PlainDoc);

        Session session = RunSchema(file, PickerSession(SettingsBeside(file)), 160, 24);

        Assert.Contains("^K Schema", session.Screens[0].Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void The_start_picker_row_leads_with_Enter_Open_and_ends_with_the_quit_keys()
    {
        Assert.Equal("Enter Open  Del Remove  ^O Open  0-9 Select  Esc/^Q Quit", CfgeditHints.Picker.Text);
    }

    [Fact]
    public void The_picker_over_the_main_window_row_has_Esc_Back_and_Ctrl_Q_Quit()
    {
        Assert.Equal("Enter Open  Del Remove  ^O Open  0-9 Select  Esc Back  ^Q Quit", CfgeditHints.OpenPicker.Text);
    }
}
