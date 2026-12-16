using System.Runtime.ExceptionServices;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The dialogs of a window are hosted in its tab (see the design doc's "Dialogs in a tab"): the window is the scope's root, so each dialog is shown
/// over it with the application's top runnable unchanged. An answer reaches its callback one step after the dialog has closed, Esc cancels it, and
/// a save over a change on disk completes its session save exactly once.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ScopedDialogTests : IDisposable
{
    // Five data rows, with the name column text the tests change.
    private const string Rows = "id,name\n1,alpha\n2,beta\n3,gamma\n4,delta\n5,epsilon\n";

    // A row whose name has a line break, so that its value is edited in the multi-line editor.
    private const string Multiline = "id,name\n1,\"first\nsecond\"\n";

    // The most ticks a scenario runs, and the most a wait for a condition takes: each tick is 20 ms.
    private const int MaxTicks = 3000;
    private const int MaxWaitTicks = 400;

    private readonly WindowFixture _fixture = new();

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void Go_to_is_hosted_in_its_tab_and_moves_the_cursor_to_the_row_it_names_once_it_closes()
    {
        Scenario("goto.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.GoToKey);
            GoToDialog dialog = Assert.IsType<GoToDialog>(rig.Scope.TopDialog);
            Assert.Equal("Go to", dialog.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // The field is prefilled with the cursor's row, selected: typing 4 and Enter goes to the fourth row.
            rig.App.Keyboard.RaiseKeyDownEvent(new Key('4'));
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);

            // The cursor moves when the dialog has closed, one step later.
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the go-to dialog closed")) yield return tick;
            Assert.Equal(3, rig.Window.Model.Position.Row);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_go_to_closes_it_in_its_tab_and_leaves_the_cursor()
    {
        Scenario("goto-esc.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.GoToKey);
            Assert.IsType<GoToDialog>(rig.Scope.TopDialog);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the go-to dialog closed")) yield return tick;
            Assert.Equal(0, rig.Window.Model.Position.Row);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Replace_is_hosted_in_its_tab_and_replaces_once_it_is_answered()
    {
        Scenario("replace.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.ReplaceKey);
            ReplaceDialog dialog = Assert.IsType<ReplaceDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            dialog.Find.Text = "alpha";
            dialog.Replacement.Text = "omega";
            dialog.Buttons.Single(button => button.Text == "Replace all").InvokeCommand(Command.Accept);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the Replace dialog closed")) yield return tick;
            foreach (bool tick in Until(() => WindowFixture.Rows(rig.Window.Document)[0][1] == "omega", "the replace was applied")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_of_the_replace_dialog_and_wraps()
    {
        Scenario("replace-tab.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.ReplaceKey);
            ReplaceDialog dialog = Assert.IsType<ReplaceDialog>(rig.Scope.TopDialog);
            View[] stops = [dialog.Find, dialog.Replacement, dialog.CaseBox, dialog.WordBox, dialog.RegexBox, .. dialog.Buttons];
            foreach (bool tick in TabOrder.Steps(rig.App, stops)) yield return tick;

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the Replace dialog closed")) yield return tick;
        }
    }

    [Fact]
    public void Tab_moves_through_the_editor_and_its_buttons_and_wraps()
    {
        Scenario("editor-tab.csv", Multiline, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorRight);
            rig.Window.NewKeyDownEvent(MainWindow.MultilineKey);
            ValueEditorDialog dialog = Assert.IsType<ValueEditorDialog>(rig.Scope.TopDialog);
            View[] stops = [dialog.Area, .. dialog.Buttons];
            foreach (bool tick in TabOrder.Steps(rig.App, stops)) yield return tick;

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
        }
    }

    [Fact]
    public void Replace_with_an_empty_find_keeps_its_message_in_the_dialog_and_Esc_closes_it()
    {
        Scenario("replace-empty.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.ReplaceKey);
            ReplaceDialog dialog = Assert.IsType<ReplaceDialog>(rig.Scope.TopDialog);

            // The refusal is shown in the dialog itself: the dialog stays the top of its tab, and it keeps the focus.
            dialog.Buttons.Single(button => button.Text == "Replace all").InvokeCommand(Command.Accept);
            Assert.Equal(ReplaceDialog.EmptyFind, dialog.Message);
            Assert.Same(dialog, rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            Assert.True(rig.Scope.HasOpenDialog);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the Replace dialog closed")) yield return tick;
            Assert.False(rig.Window.Document.IsDirty);
        }
    }

    [Fact]
    public void The_multi_line_editor_is_hosted_in_its_tab_and_applies_its_text_once_it_is_committed()
    {
        Scenario("editor.csv", Multiline, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorRight);
            rig.Window.NewKeyDownEvent(MainWindow.MultilineKey);
            ValueEditorDialog dialog = Assert.IsType<ValueEditorDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            dialog.Area.Text = "changed";
            dialog.Area.NewKeyDownEvent(Key.Enter.WithCtrl);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            foreach (bool tick in Until(() => WindowFixture.Rows(rig.Window.Document)[0][1] == "changed", "the text was applied")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_in_the_multi_line_editor_cancels_it_and_keeps_the_value()
    {
        Scenario("editor-esc.csv", Multiline, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorRight);
            rig.Window.NewKeyDownEvent(MainWindow.MultilineKey);
            ValueEditorDialog dialog = Assert.IsType<ValueEditorDialog>(rig.Scope.TopDialog);

            dialog.Area.Text = "discarded";
            dialog.Area.NewKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            Assert.Equal("first\nsecond", WindowFixture.Rows(rig.Window.Document)[0][1]);
            Assert.False(rig.Window.Document.IsDirty);
        }
    }

    [Fact]
    public void A_change_on_disk_of_a_dirty_document_is_asked_in_its_tab_and_Reload_reads_the_file_once_it_is_answered()
    {
        Scenario("changed.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            EditNameCell(rig, "9");
            Assert.True(rig.Window.Document.IsDirty);
            File.WriteAllText(rig.Path, "id,name\n1,disk\n");

            rig.Window.CheckExternalChange();
            Dialog question = Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            Assert.Equal("Changed on disk", question.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            question.Buttons.Single(button => button.Text == "Reload").InvokeCommand(Command.Accept);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            rig.Queue.WaitUntil(() => rig.Window.Document.Index.Complete);
            Assert.False(rig.Window.Document.IsDirty);
            Assert.Equal("disk", WindowFixture.Rows(rig.Window.Document)[0][1]);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_a_change_on_disk_keeps_the_edits_of_the_dirty_document()
    {
        Scenario("changed-esc.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            EditNameCell(rig, "9");
            File.WriteAllText(rig.Path, "id,name\n1,disk\n");

            rig.Window.CheckExternalChange();
            Assert.Equal("Changed on disk", Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog).Title);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the question closed")) yield return tick;
            Assert.True(rig.Window.Document.IsDirty);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Save_over_a_change_on_disk_is_asked_in_its_tab_and_Esc_completes_the_save_once_with_false()
    {
        Scenario("save-esc.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            File.WriteAllText(rig.Path, "id,name\n1,disk\n");
            var answers = new List<bool>();
            rig.Session.Save(ok => answers.Add(ok));

            Assert.Equal("Save", Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog).Title);
            Assert.Empty(answers);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);

            foreach (bool tick in Until(() => answers.Count > 0, "the save completed")) yield return tick;
            foreach (bool tick in Ticks(3)) yield return tick;
            Assert.Equal(new[] { false }, answers);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Save_over_a_change_on_disk_with_Overwrite_completes_the_save_once_with_true()
    {
        Scenario("save-overwrite.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            EditNameCell(rig, "9");
            File.WriteAllText(rig.Path, "id,name\n1,disk\n");
            var answers = new List<bool>();
            rig.Session.Save(ok => answers.Add(ok));

            Dialog question = Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            question.Buttons.Single(button => button.Text == "Overwrite").InvokeCommand(Command.Accept);

            foreach (bool tick in Until(() => answers.Count > 0, "the save completed")) yield return tick;
            foreach (bool tick in Ticks(3)) yield return tick;
            Assert.Equal(new[] { true }, answers);
            Assert.False(rig.Window.Document.IsDirty);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Layout_is_hosted_in_its_tab_and_Esc_closes_it_without_a_change()
    {
        Scenario("layout-esc.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.LayoutKey);
            Assert.IsType<LayoutDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the Layout dialog closed")) yield return tick;
            Assert.False(rig.Window.Document.IsDirty);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_column_type_picker_is_hosted_and_a_date_type_asks_its_format_in_the_tab()
    {
        Scenario("type.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.SetColumnTypeKey);
            Assert.NotNull(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            foreach (char letter in "Date")
            {
                rig.App.Keyboard.RaiseKeyDownEvent(new Key(letter));
            }

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);

            // The format question opens in the tab once the type list has closed.
            foreach (bool tick in Until(() => rig.Scope.TopDialog is ColumnDateFormatDialog, "the date format question opened")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the date format question closed")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void A_deleted_file_is_asked_in_its_tab_and_Close_closes_the_tab_once_answered()
    {
        Scenario("deleted.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            File.Delete(rig.Path);
            rig.Window.CheckExternalChange();
            Dialog question = Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            Assert.Equal("Deleted", question.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // The window's stop on close is the host's business: the test's host only records the close.
            rig.Host.Window = null;
            question.Buttons.Single(button => button.Text == "Close").InvokeCommand(Command.Accept);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the deleted question closed")) yield return tick;
            Assert.Same(rig.Session, Assert.Single(rig.Host.Closed));
        }
    }

    [Fact]
    public void The_value_viewer_is_hosted_in_its_tab_inside_it_and_Esc_closes_it()
    {
        Scenario("viewer.csv", Rows, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(Key.CursorRight);
            rig.Window.NewKeyDownEvent(MainWindow.ShowValuePaletteKey);
            ValueDialog dialog = Assert.IsType<ValueDialog>(rig.Scope.TopDialog);
            Assert.Equal("name", dialog.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            Assert.True(TabOnScreen(rig).Contains(dialog.FrameToScreen()), "The value viewer is not inside its tab.");

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the value viewer closed")) yield return tick;
            Assert.False(rig.Window.Document.IsDirty);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_column_type_picker_opened_from_a_header_is_placed_at_the_header_when_hosted()
    {
        Scenario("picker-type.csv", Rows, Steps, width: 100, height: 24);

        IEnumerable<bool> Steps(Rig rig)
        {
            DataGrid grid = rig.Window.SubViews.OfType<DataGrid>().Single();
            System.Drawing.Rectangle header = grid.VisibleCellBounds(-1, 1) ?? throw new InvalidOperationException("The name header is not shown.");

            // The header's menu is the palette of the right click, and its command runs with the header as the menu target.
            ChooseMenuCommand(rig.App, () => rig.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(header.X + 1, header.Bottom - 1) }), "Set column type");

            View picker = Assert.IsAssignableFrom<View>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            AssertPlacedAt(rig, picker, header);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the type picker closed")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_function_picker_opened_from_a_formula_field_is_placed_at_the_field_when_hosted()
    {
        Scenario("picker-formula.csv", Rows, Steps, width: 100, height: 24);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.NewKeyDownEvent(MainWindow.FormulaAreaKey);
            rig.Window.NewKeyDownEvent(MainWindow.EditKey);
            CellField field = rig.Window.SubViews.OfType<DataGrid>().Single().SubViews.OfType<CellField>().Single();
            field.SelectAll();
            foreach (char letter in "=sUm")
            {
                rig.App.Keyboard.RaiseKeyDownEvent(new Key(letter));
            }

            System.Drawing.Rectangle anchor = field.FrameToScreen();
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Space.WithCtrl);

            View picker = Assert.IsAssignableFrom<View>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            // The picker is as tall as the tab (its list is longer than the tab), so it fits neither below nor above the field. The placement
            // is then beside the field's right edge, at the top of the tab (MenuAnchor's rule), and it is inside the tab.
            System.Drawing.Rectangle tab = TabOnScreen(rig);
            System.Drawing.Rectangle frame = picker.FrameToScreen();
            Assert.Equal(tab.Top, frame.Y);
            Assert.Equal(anchor.Right, frame.X);
            Assert.True(frame.Bottom <= tab.Bottom, "The function picker leaves the tab at the bottom.");
            Assert.True(frame.Right <= tab.Right, "The function picker leaves the tab on the right.");

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the function picker closed")) yield return tick;
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    // The tab's rectangle on the screen: its origin is below the tab bar, so it is not the screen's origin.
    private static System.Drawing.Rectangle TabOnScreen(Rig rig) =>
        new(rig.Window.ViewportToScreen(System.Drawing.Point.Empty), rig.Window.Viewport.Size);

    // A picker hosted in the tab is placed at its anchor: its top at the anchor's bottom edge, its left at the anchor's left, moved left when it
    // would leave the tab on the right. It is inside the tab on the screen.
    private static void AssertPlacedAt(Rig rig, View picker, System.Drawing.Rectangle anchor)
    {
        System.Drawing.Rectangle tab = TabOnScreen(rig);
        Assert.Equal(TabTop, tab.Y);
        System.Drawing.Rectangle frame = picker.FrameToScreen();
        Assert.True(tab.Contains(frame), $"The picker {frame} is outside the tab {tab}.");
        Assert.Equal(anchor.Bottom, frame.Y);
        Assert.Equal(Math.Clamp(anchor.X, tab.Left, tab.Right - frame.Width), frame.X);
    }

    // Runs the palette that open() shows, and chooses the command with the name, which the palette filters by.
    private static void ChooseMenuCommand(IApplication app, Action open, string command)
    {
        using var palette = new DialogWatch(app, "the command palette", view => view is CommandPaletteDialog, _ =>
        {
            foreach (char letter in command)
            {
                app.Keyboard.RaiseKeyDownEvent(new Key(letter));
            }

            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });
        open();
        palette.Finish();
    }

    // Types a character into the name cell of the first row, as F2 and Enter do (the cell is changed and the document is dirty).
    private static void EditNameCell(Rig rig, string text)
    {
        rig.Window.NewKeyDownEvent(Key.CursorRight);
        rig.Window.NewKeyDownEvent(MainWindow.EditKey);
        rig.App.Keyboard.RaiseKeyDownEvent(new Key(text[0]));
        rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
    }

    // The rows the tab area is below the top of the screen (as termex's tab bar leaves it), so that the tab's origin is not the screen's.
    private const int TabTop = 2;

    // The window's tab, marked as the scope of its dialogs, in the application's top window, below a tab bar. The steps run on the application's loop.
    private void Scenario(string name, string text, Func<Rig, IEnumerable<bool>> steps, int width = WindowFixture.Width, int height = WindowFixture.Height)
    {
        OpenedCsv file = _fixture.Opened(name, text);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height + TabTop);
        var queue = new PostQueue();
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, null, watchDisk: false);
        host.Window = window;
        window.WriteRaw = _ => { };
        var session = new CsvEditorSession(window, file.Path);
        session.Activate();
        // Without a border, the tab's origin is exactly TabTop rows down the screen.
        var outer = new Window { X = 0, Y = 0, Width = width, Height = height + TabTop, BorderStyle = LineStyle.None };
        outer.Add(window);
        window.X = 0;
        window.Y = TabTop;
        window.Width = width;
        window.Height = height;
        DialogScope scope = DialogScope.Mark(window);

        try
        {
            RunScenario(app, outer, queue, () => steps(new Rig(app, outer, window, session, scope, queue, file.Path, host)));
        }
        finally
        {
            window.Dispose();
        }
    }

    // Runs the steps on timer ticks: a step that yields waits one tick, so that the deferred teardown of a dialog runs. The background posts are
    // applied on each tick. A step that fails, or that does not finish in time, stops the loop, so a dialog left open cannot hang the run.
    private static void RunScenario(IApplication app, Window root, PostQueue queue, Func<IEnumerable<bool>> steps)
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

                queue.Drain();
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

    // Lets the loop run the given number of ticks.
    private static IEnumerable<bool> Ticks(int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return true;
        }
    }

    // What a step needs: the application, the top window, the tab that is the scope's root (the window), its session, the scope, the queue of its
    // background posts, the path of its file, and the host that records the closes.
    private sealed record Rig(IApplication App, Window Outer, MainWindow Window, IEditorSession Session, DialogScope Scope, PostQueue Queue, string Path, FakeEditorHost Host);
}
