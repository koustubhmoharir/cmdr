using System.Runtime.ExceptionServices;
using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// The dialogs of the window are hosted in its tab (see the design doc's "Dialogs in a tab"): the window is the scope's root, so each dialog
/// is shown over it with the application's top runnable unchanged. An answer reaches its continuation one step after the dialog has closed,
/// Esc cancels it, and a validation error keeps the prompt open with the focus in it.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ScopedDialogTests : IDisposable
{
    // The most ticks a scenario runs, and the most a wait for a condition takes: each tick is 20 ms.
    private const int MaxTicks = 3000;
    private const int MaxWaitTicks = 400;

    // The rows the tab area is below the top of the screen (as termex's tab bar leaves it), so that the tab's origin is not the screen's.
    private const int TabTop = 2;
    private const int Width = 80;
    private const int Height = 24;

    private const string SchemaName = "cfg.schema.json";

    // The label is the only property the object lacks, so the property list has one row for it and Other key….
    private const string Schema = """
        {
          "type": "object",
          "properties": {
            "name": { "type": "string", "description": "The name." },
            "label": { "type": "string", "description": "A label." }
          }
        }
        """;

    private const string Element = "<item/>\n";
    private const string Member = "{\n  \"name\": \"web\"\n}\n";

    // A container with one child, and the text the file has on disk after another program changed it.
    private const string Box = "{\n  \"box\": {\n    \"a\": 1\n  }\n}\n";
    private const string Disk = "{\n  \"name\": \"disk\"\n}\n";
    private const string BadText = "{\"a\" 1}";

    private readonly List<string> _folders = [];

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Plus_is_hosted_in_its_tab_and_the_attribute_is_added_once_the_prompt_is_answered()
    {
        Scenario("item.xml", Element, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('+'));
            TextPromptDialog prompt = Assert.IsType<TextPromptDialog>(rig.Scope.TopDialog);
            Assert.Equal("Add attribute", prompt.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            prompt.Field.Text = "lang";
            Press(prompt, "OK");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the prompt closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("lang=\"\"", StringComparison.Ordinal), "the attribute was added")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void A_name_the_document_refuses_keeps_the_prompt_open_with_its_error_and_the_focus_in_it()
    {
        Scenario("item-error.xml", Element, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('+'));
            TextPromptDialog prompt = Assert.IsType<TextPromptDialog>(rig.Scope.TopDialog);

            // The refusal stacks inside the prompt: the prompt stays the tab's top dialog, and it keeps the focus.
            prompt.Field.Text = "1bad";
            Press(prompt, "OK");
            Assert.NotEmpty(prompt.ErrorText);
            Assert.Same(prompt, rig.Scope.TopDialog);
            Assert.True(prompt.Field.HasFocus);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            Assert.DoesNotContain("bad", DocumentText(rig.Window), StringComparison.Ordinal);

            // Esc cancels it: nothing is added.
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the prompt closed")) yield return tick;
            Assert.Equal(Element, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Tab_moves_through_the_field_and_buttons_of_the_prompt_and_wraps_in_its_tab()
    {
        Scenario("tab-prompt.xml", Element, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('+'));
            TextPromptDialog prompt = Assert.IsType<TextPromptDialog>(rig.Scope.TopDialog);

            View[] stops = [prompt.Field, .. prompt.Buttons];
            foreach (bool tick in TabOrder.Steps(rig.App, stops)) yield return tick;

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the prompt closed")) yield return tick;
            Assert.Equal(Element, DocumentText(rig.Window));
        }
    }

    [Fact]
    public void Esc_on_the_attribute_prompt_cancels_it_in_its_tab()
    {
        Scenario("item-esc.xml", Element, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('+'));
            Assert.IsType<TextPromptDialog>(rig.Scope.TopDialog);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the prompt closed")) yield return tick;
            Assert.Equal(Element, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_type_menu_is_hosted_and_the_type_is_set_once_the_menu_is_answered()
    {
        Scenario("type.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('t'));
            ChoiceDialog menu = Assert.IsType<ChoiceDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // The second kind is number, the first is string: the value is then the text "web" as a number, which is 0.
            menu.List.SelectedItem = 1;
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the menu closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("\"name\": 0", StringComparison.Ordinal), "the type was set")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_the_type_menu_cancels_it_in_its_tab_and_changes_nothing()
    {
        Scenario("type-esc.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('t'));
            Assert.IsType<ChoiceDialog>(rig.Scope.TopDialog);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the menu closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_add_dialog_is_hosted_and_the_member_is_added_once_it_is_answered()
    {
        Scenario("add.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('a'));
            AddDialog add = Assert.IsType<AddDialog>(rig.Scope.TopDialog);
            Assert.Equal("Add after $.name", add.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            add.NameField.Text = "title";
            Press(add, "OK");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the add dialog closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("\"title\": \"\"", StringComparison.Ordinal), "the member was added")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Tab_moves_through_the_fields_and_buttons_of_the_add_dialog_and_wraps_in_its_tab()
    {
        Scenario("add-tab.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('a'));
            AddDialog add = Assert.IsType<AddDialog>(rig.Scope.TopDialog);

            // The kind, then the fields the kind shows, then the buttons.
            View[] fields = [add.NameField, add.TextField];
            View[] stops = [add.KindView, .. fields.Where(field => field.Visible), .. add.Buttons];
            foreach (bool tick in TabOrder.Steps(rig.App, stops)) yield return tick;

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the add dialog closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
        }
    }

    [Fact]
    public void Esc_on_the_add_dialog_cancels_it_in_its_tab_and_adds_nothing()
    {
        Scenario("add-esc.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('a'));
            Assert.IsType<AddDialog>(rig.Scope.TopDialog);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the add dialog closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_property_list_is_hosted_and_the_property_it_picks_is_added_once_it_is_answered()
    {
        Scenario("list.json", Member, steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('a'));
            ListRowsDialog list = Assert.IsType<ListRowsDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // The first row is the one property the object lacks: label.
            Assert.Contains("label", list.VisibleTexts);
            list.List.SelectedItem = 0;
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the list closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("\"label\": \"\"", StringComparison.Ordinal), "the property was added")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_the_property_list_cancels_it_in_its_tab_and_adds_nothing()
    {
        Scenario("list-esc.json", Member, steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('a'));
            Assert.IsType<ListRowsDialog>(rig.Scope.TopDialog);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the list closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_multiline_editor_is_hosted_and_its_text_is_committed_once_it_is_answered()
    {
        Scenario("multi.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(Key.Enter.WithCtrl);
            MultilineEditor editor = Assert.IsType<MultilineEditor>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            editor.Area.Text = "first line\nsecond line";
            Press(editor, "OK");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("second line", StringComparison.Ordinal), "the text was committed")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Tab_moves_through_the_text_and_buttons_of_the_multiline_editor_and_wraps_in_its_tab()
    {
        Scenario("multi-tab.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(Key.Enter.WithCtrl);
            MultilineEditor editor = Assert.IsType<MultilineEditor>(rig.Scope.TopDialog);

            View[] stops = [editor.Area, .. editor.Buttons];
            foreach (bool tick in TabOrder.Steps(rig.App, stops)) yield return tick;

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
        }
    }

    [Fact]
    public void Esc_on_the_multiline_editor_cancels_it_in_its_tab_and_changes_nothing()
    {
        Scenario("multi-esc.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(Key.Enter.WithCtrl);
            MultilineEditor editor = Assert.IsType<MultilineEditor>(rig.Scope.TopDialog);
            editor.Area.Text = "discarded";
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Help_is_hosted_in_its_tab_and_Esc_closes_it()
    {
        Scenario("help.json", Member, steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.F1);
            Assert.IsType<HelpDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the help closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_problems_list_is_hosted_and_Enter_goes_to_the_problem_it_picks()
    {
        Scenario("problems.json", "{\n  \"name\": 5\n}\n", steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(new Key('!'));
            Assert.IsType<ProblemsDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // The one row is the problem of $.name: Enter closes the list and puts the cursor on it.
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the problems closed")) yield return tick;
            Assert.Equal("$.name", PathText.Format(rig.Window.Controller.Document, rig.Window.Tree.CursorNode!, null));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_schema_picker_and_its_URL_prompt_are_hosted_and_the_reference_is_written_once_the_question_is_answered()
    {
        Scenario("picked.json", Member, steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.K.WithCtrl);
            SchemaPickDialog picker = Assert.IsType<SchemaPickDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            int url = picker.VisibleTexts.ToList().FindIndex(text => text.Contains("URL", StringComparison.Ordinal));
            Assert.True(url >= 0, "the picker lists URL…");
            picker.List.SelectedItem = url;
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);

            // The picker's callback runs as it closes, and opens the URL prompt in the same tab.
            foreach (bool tick in Until(() => rig.Scope.TopDialog is TextPromptDialog { Title: "Schema URL" }, "the URL prompt opened")) yield return tick;
            TextPromptDialog prompt = Assert.IsType<TextPromptDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // The schema is the file beside the document: its path is a usable reference.
            prompt.Field.Text = Path.Combine(Path.GetDirectoryName(rig.FilePath)!, SchemaName);
            Press(prompt, "OK");

            // A JSON document offers to write its reference: Yes writes "$schema" as one edit.
            foreach (bool tick in Until(() => rig.Scope.TopDialog is Dialog { Title: "Schema reference" }, "the reference question opened")) yield return tick;
            Press(Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog), "Yes");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("$schema", StringComparison.Ordinal), "the reference was written")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Changing_a_container_with_children_asks_in_its_tab_and_changes_it_once_Change_is_answered()
    {
        Scenario("discard.json", Box, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('t'));
            ChoiceDialog menu = Assert.IsType<ChoiceDialog>(rig.Scope.TopDialog);

            // The menu lists the kinds in order, string first: the box becomes a string, which drops its child.
            menu.List.SelectedItem = 0;
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => rig.Scope.TopDialog is Dialog { Title: "Type" }, "the discard question opened")) yield return tick;
            Press(Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog), "Change");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("\"box\": \"\"", StringComparison.Ordinal), "the type was changed")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_the_discard_question_keeps_the_children()
    {
        Scenario("discard-esc.json", Box, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorDown);
            rig.Window.NewKeyDownEvent(new Key('t'));
            ChoiceDialog menu = Assert.IsType<ChoiceDialog>(rig.Scope.TopDialog);
            menu.List.SelectedItem = 0;
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => rig.Scope.TopDialog is Dialog { Title: "Type" }, "the discard question opened")) yield return tick;
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.Equal(Box, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void A_file_changed_on_disk_asks_in_its_tab_and_Reload_reloads_it_once_answered()
    {
        Scenario("changed.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            EditName(rig, "gw");
            File.WriteAllText(rig.FilePath, Disk);
            rig.Window.CheckExternalChange();
            Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            Assert.Equal("Changed on disk", ((Dialog)rig.Scope.TopDialog!).Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            Press(Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog), "Reload");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.Contains("disk", DocumentText(rig.Window), StringComparison.Ordinal);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_the_changed_on_disk_question_keeps_mine()
    {
        Scenario("changed-esc.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            EditName(rig, "gw");
            File.WriteAllText(rig.FilePath, Disk);
            rig.Window.CheckExternalChange();
            Assert.Equal("Changed on disk", ((Dialog)Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog)).Title);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.Contains("gw", DocumentText(rig.Window), StringComparison.Ordinal);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Ctrl_S_on_a_file_changed_on_disk_asks_in_its_tab_and_Cancel_saves_nothing()
    {
        Scenario("save-changed.json", Member, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            EditName(rig, "gw");
            File.WriteAllText(rig.FilePath, Disk);
            rig.Window.NewKeyDownEvent(Key.S.WithCtrl);
            Assert.Equal("Save", ((Dialog)Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog)).Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            Press(Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog), "Cancel");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.Equal(Disk, File.ReadAllText(rig.FilePath));
            Assert.Contains("gw", DocumentText(rig.Window), StringComparison.Ordinal);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Ctrl_S_on_text_that_does_not_parse_asks_save_anyway_in_its_tab_and_Save_writes_it()
    {
        // A file that does not parse opens in text mode, so Ctrl+S asks about saving it as it is.
        Scenario("save-anyway.json", BadText, steps: Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.S.WithCtrl);
            Assert.Equal("Save", ((Dialog)Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog)).Title);
            Assert.False(rig.Window.Saved);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            Press(Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog), "Save");
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            foreach (bool tick in Until(() => rig.Window.Saved, "the text was saved")) yield return tick;
            Assert.Equal(BadText, File.ReadAllText(rig.FilePath));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Choose_file_in_the_picker_opens_the_file_dialog_in_the_tab_and_the_file_chosen_is_written_once_the_question_is_answered()
    {
        Scenario("choose-file.json", Member, steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.K.WithCtrl);
            SchemaPickDialog picker = Assert.IsType<SchemaPickDialog>(rig.Scope.TopDialog);
            picker.List.SelectedItem = picker.VisibleTexts.ToList().FindIndex(text => text.Contains("Choose file", StringComparison.Ordinal));
            Assert.True(picker.List.SelectedItem >= 0, "the picker lists Choose file…");
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);

            // The file dialog opens in the tab once the picker closes, in the document's folder.
            foreach (bool tick in Until(() => rig.Scope.TopDialog is Dialog<string?> { Title: "Open file" }, "the file dialog opened")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.L.WithCtrl);
            foreach (char ch in Path.Combine(Path.GetDirectoryName(rig.FilePath)!, SchemaName))
            {
                rig.App.Keyboard.RaiseKeyDownEvent(new Key(ch));
            }

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);

            // The chosen file is the reference, which a JSON document offers to write.
            foreach (bool tick in Until(() => rig.Scope.TopDialog is Dialog { Title: "Schema reference" }, "the reference question opened")) yield return tick;
            Press(Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog), "Yes");
            foreach (bool tick in Until(() => DocumentText(rig.Window).Contains("$schema", StringComparison.Ordinal), "the reference was written")) yield return tick;
            Assert.Contains(SchemaName, DocumentText(rig.Window), StringComparison.Ordinal);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_the_file_dialog_of_the_picker_cancels_it_in_its_tab_and_writes_nothing()
    {
        Scenario("choose-file-esc.json", Member, steps: Steps, schema: Schema);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.K.WithCtrl);
            SchemaPickDialog picker = Assert.IsType<SchemaPickDialog>(rig.Scope.TopDialog);
            picker.List.SelectedItem = picker.VisibleTexts.ToList().FindIndex(text => text.Contains("Choose file", StringComparison.Ordinal));
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => rig.Scope.TopDialog is Dialog<string?> { Title: "Open file" }, "the file dialog opened")) yield return tick;

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the file dialog closed")) yield return tick;
            Assert.Equal(Member, DocumentText(rig.Window));
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    // The document's name is edited in its inline field: the value becomes gw, so the document is dirty.
    private static void EditName(Rig rig, string value)
    {
        rig.Window.NewKeyDownEvent(Key.CursorDown);
        rig.Window.NewKeyDownEvent(Key.Enter);
        rig.Window.NewKeyDownEvent(Key.End);
        for (int i = 0; i < 3; i++)
        {
            rig.Window.NewKeyDownEvent(Key.Backspace);
        }

        foreach (char ch in value)
        {
            rig.Window.NewKeyDownEvent(new Key(ch));
        }

        rig.Window.NewKeyDownEvent(Key.Enter);
    }

    // Yields three ticks: a key's effect is seen after DialogScope has pulled the focus back, a few ticks later.
    private static IEnumerable<bool> Settle()
    {
        yield return true;
        yield return true;
        yield return true;
    }

    // Presses the button with the given label (its mnemonic underscore removed), as the user's Enter or click does.
    private static void Press<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    private static string DocumentText(MainWindow window) => Encoding.UTF8.GetString(window.Controller.Document.Source.Encode());

    // The window's tab, marked as the scope of its dialogs, in the application's top window, below a tab bar. The steps run on the application's loop.
    private void Scenario(string name, string text, Func<Rig, IEnumerable<bool>> steps, string? schema = null)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cfg-scoped-{Guid.NewGuid():N}"[..24]);
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var file = new OpenedFile(path, DocumentFile.Open(path, Formats.ForPath(name)!));

        SchemaSession? session = null;
        if (schema is not null)
        {
            string schemaPath = Path.Combine(dir, SchemaName);
            File.WriteAllText(schemaPath, schema, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            session = new SchemaSession(new SchemaOptions(schemaPath, false), CfgeditSettings.Defaults(), SchemaSession.DefaultSources(null));
        }

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height + TabTop);
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, schema: session);
        host.Window = window;

        // Without a border, the tab's origin is exactly TabTop rows down the screen.
        var outer = new Window { X = 0, Y = 0, Width = Width, Height = Height + TabTop, BorderStyle = LineStyle.None };
        outer.Add(window);
        window.X = 0;
        window.Y = TabTop;
        window.Width = Width;
        window.Height = Height;
        DialogScope scope = DialogScope.Mark(window);

        try
        {
            RunScenario(app, outer, () => steps(new Rig(app, outer, window, scope, path)));
        }
        finally
        {
            window.Dispose();
        }
    }

    // Runs the steps on timer ticks: a step that yields waits one tick, so that the deferred teardown of a dialog runs. A step that fails, or that
    // does not finish in time, stops the loop, so a dialog left open cannot hang the run.
    internal static void RunScenario(IApplication app, Window root, Func<IEnumerable<bool>> steps)
    {
        IEnumerator<bool> scenario = steps().GetEnumerator();
        Exception? error = null;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            try
            {
                if (++ticks > MaxTicks)
                {
                    throw new TimeoutException("The scenario did not finish.");
                }

                if (scenario.MoveNext())
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }

            if (app.TopRunnable is { } top)
            {
                app.RequestStop(top);
            }

            app.RequestStop(root);
            return false;
        });
        app.Run(root);

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    // Waits, one tick at a time, until the condition is true.
    internal static IEnumerable<bool> Until(Func<bool> condition, string what)
    {
        int waited = 0;
        while (!condition())
        {
            if (++waited > MaxWaitTicks)
            {
                throw new TimeoutException($"{what} did not come true.");
            }

            yield return true;
        }
    }

    /// <summary>The objects a scenario works with: the application, the tab's root, the window in it, the tab's scope, and the document's file.</summary>
    private sealed record Rig(IApplication App, Window Outer, MainWindow Window, DialogScope Scope, string FilePath);
}
