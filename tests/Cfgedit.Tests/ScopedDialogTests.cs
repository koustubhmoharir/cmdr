using System.Runtime.ExceptionServices;
using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Tui;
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

    // Presses the button with the given label (its mnemonic underscore removed), as the user's Enter or click does.
    private static void Press(Dialog<bool> dialog, string label) =>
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
            RunScenario(app, outer, () => steps(new Rig(app, outer, window, scope)));
        }
        finally
        {
            window.Dispose();
        }
    }

    // Runs the steps on timer ticks: a step that yields waits one tick, so that the deferred teardown of a dialog runs. A step that fails, or that
    // does not finish in time, stops the loop, so a dialog left open cannot hang the run.
    private static void RunScenario(IApplication app, Window root, Func<IEnumerable<bool>> steps)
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
    private static IEnumerable<bool> Until(Func<bool> condition, string what)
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

    /// <summary>The objects a scenario works with: the application, the tab's root, the window in it, and the tab's scope.</summary>
    private sealed record Rig(IApplication App, Window Outer, MainWindow Window, DialogScope Scope);
}
