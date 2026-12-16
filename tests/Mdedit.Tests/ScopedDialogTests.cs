using System.Runtime.ExceptionServices;
using System.Text;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Mdedit.Tests;

/// <summary>
/// The questions of a window that are hosted in its tab (see the design doc's "Dialogs in a tab"): go to line, the question about a change on
/// disk, and the render question of a large file. Each is shown over the window in its tab, so the application's top runnable stays the
/// tab's own window. It is answered in its tab, and the flow it belongs to continues once the dialog has closed.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ScopedDialogTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;
    private const string Small = "# Install\n\nIntro text.\n\n## Linux\n\n- step one\n- step two\n";

    // The most ticks a scenario runs, and the most a wait for a condition takes: each tick is 20 ms.
    private const int MaxTicks = 3000;
    private const int MaxWaitTicks = 400;

    private readonly List<string> _folders = [];

    [Fact]
    public void Go_to_line_is_hosted_in_its_tab_and_Enter_goes_to_the_line_once_the_dialog_has_closed()
    {
        Scenario(Opened(Small), largeFileBytes: null, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            rig.Window.NewKeyDownEvent(MainWindow.GoToLineKey);

            GoToLineDialog dialog = Assert.IsType<GoToLineDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // Line 3 is "Intro text.", which starts at offset 11.
            dialog.Field.Text = "3";
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the go-to-line dialog closed")) yield return tick;

            Assert.Equal(11, rig.Window.View.CursorOffset);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_cancels_go_to_line_in_its_tab_and_the_caret_stays()
    {
        Scenario(Opened(Small), largeFileBytes: null, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            int before = rig.Window.View.CursorOffset;
            rig.Window.NewKeyDownEvent(MainWindow.GoToLineKey);
            Assert.IsType<GoToLineDialog>(rig.Scope.TopDialog);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the go-to-line dialog closed")) yield return tick;

            Assert.Equal(before, rig.Window.View.CursorOffset);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void A_change_on_disk_is_asked_in_the_tab_and_Reload_replaces_the_text_once_the_question_has_closed()
    {
        OpenedFile file = Opened(Small);
        Scenario(file, largeFileBytes: null, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            MakeDirtyAndChangeOnDisk(rig, file.Path);
            rig.Window.CheckExternalChange();

            Dialog question = Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            Assert.Equal("Changed on disk", question.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            Assert.True(rig.Window.Dirty);

            // A second check while the question is open asks nothing more: the external check waits for the answer.
            rig.Window.CheckExternalChange();
            Assert.Same(question, rig.Scope.TopDialog);

            question.Buttons.Single(button => button.Text == "Reload").InvokeCommand(Command.Accept);

            // The answer is applied when the dialog has closed, one step later.
            Assert.True(rig.Scope.HasOpenDialog);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the changed-on-disk question closed")) yield return tick;

            Assert.False(rig.Window.Dirty);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_on_the_change_on_disk_question_keeps_mine_and_the_edits_stay()
    {
        OpenedFile file = Opened(Small);
        Scenario(file, largeFileBytes: null, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            MakeDirtyAndChangeOnDisk(rig, file.Path);
            rig.Window.CheckExternalChange();
            Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the changed-on-disk question closed")) yield return tick;

            Assert.True(rig.Window.Dirty);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void The_render_question_of_a_large_file_is_asked_in_the_tab_and_Cancel_keeps_the_edit_mode()
    {
        Scenario(Opened(Small), largeFileBytes: 10, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            // A large file opens in edit mode, so Ctrl+E shows the view, which renders the file first.
            rig.Window.ActivateSession();
            rig.Window.NewKeyDownEvent(Key.E.WithCtrl);

            Dialog question = Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            Assert.Equal("Large file", question.Title);
            Assert.False(rig.Window.View.Visible);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the render question closed")) yield return tick;
            Assert.False(rig.Window.View.Visible);

            // Render is the default: Enter shows the view once the question has closed.
            rig.Window.NewKeyDownEvent(Key.E.WithCtrl);
            Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the render question closed")) yield return tick;

            Assert.True(rig.Window.View.Visible);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    // Types a character into the editor, so the document is dirty, then changes the file on disk behind the window's back.
    [Fact]
    public void The_outline_is_hosted_in_its_tab_and_Enter_goes_to_the_chosen_heading_once_it_has_closed()
    {
        Scenario(Opened(Small), largeFileBytes: null, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            rig.Window.NewKeyDownEvent(MainWindow.OutlineKey);

            OutlineDialog dialog = Assert.IsType<OutlineDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            dialog.Filter.Text = "linux";
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the outline closed")) yield return tick;

            Assert.Equal(Small.IndexOf("Linux", StringComparison.Ordinal), rig.Window.View.CursorOffset);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Esc_in_the_hosted_outline_changes_neither_the_caret_nor_the_top_line()
    {
        Scenario(Opened(Small), largeFileBytes: null, Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            rig.Window.ActivateSession();
            int before = rig.Window.View.CursorOffset;
            rig.Window.NewKeyDownEvent(MainWindow.OutlineKey);
            Assert.IsType<OutlineDialog>(rig.Scope.TopDialog);

            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the outline closed")) yield return tick;

            Assert.Equal(before, rig.Window.View.CursorOffset);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    private static void MakeDirtyAndChangeOnDisk(Rig rig, string path)
    {
        rig.Window.NewKeyDownEvent(Key.E.WithCtrl);
        rig.App.Keyboard.RaiseKeyDownEvent(new Key('X'));
        File.WriteAllText(path, "# Changed on disk\n");
    }

    // The window in its tab, which is the scope's root, and the tab in the application's top window. The steps run on the application's loop.
    private static void Scenario(OpenedFile file, long? largeFileBytes, Func<Rig, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        var host = new FakeEditorHost(app);
        using var window = largeFileBytes is { } bytes
            ? new MainWindow(file, host, largeFileBytes: bytes)
            : new MainWindow(file, host);
        host.Window = window;
        window.ShowEditableView();

        window.X = 0;
        window.Y = 0;
        window.Width = Dim.Fill();
        window.Height = Dim.Fill();
        var tab = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        tab.Add(window);
        var outer = new Window { X = 0, Y = 0, Width = Width, Height = Height };
        outer.Add(tab);
        DialogScope scope = DialogScope.Mark(tab);

        RunScenario(app, outer, () => steps(new Rig(app, outer, scope, window)));
    }

    // Runs the steps on timer ticks: a step that yields waits one tick, so that the deferred teardown of a dialog runs. A step that fails, or
    // that does not finish in time, stops the loop, so a dialog left open cannot hang the run.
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

    private OpenedFile Opened(string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mdedit-scoped-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, "notes.md");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return MdeditHost.Load(path);
    }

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

    // What a step needs: the application, the top window, the tab's scope, and the window of the tab.
    private sealed record Rig(IApplication App, Window Outer, DialogScope Scope, MainWindow Window);
}
