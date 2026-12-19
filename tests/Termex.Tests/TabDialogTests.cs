using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;
using JobFunc = System.Func<Shared.Core.FileJobRequest, Shared.Core.IFileJobHost, Shared.Core.FileJobProgress, System.Threading.CancellationToken, Shared.Core.FileJobResult>;

namespace Termex.Tests;

/// <summary>
/// The questions of the browser's tab and of a document's tab are hosted in their tab (see the design doc's "Dialogs in a tab"): a rename and its refused
/// name, a copy's conflict, the editor's go to line, replace and change on disk, and the open shell question. Each is answered in its tab, and the tab
/// that shows it keeps it when the other tabs are shown and come back.
/// </summary>
public sealed class TabDialogTests
{
    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    private static IEnumerable<View> Descendants(View view) =>
        view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    // A new folder with the given files in it. The caller deletes it.
    private static string NewFolder(params (string Name, string Text)[] files)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"termex-tab-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        foreach ((string name, string text) in files) File.WriteAllText(Path.Combine(folder, name), text);
        return folder;
    }

    // Types the text into the field of a hosted input dialog, then presses Enter.
    private static void TypeAndAccept(IApplication app, View dialog, string text)
    {
        TextField field = Descendants(dialog).OfType<TextField>().Single();
        field.Text = text;
        Press(app, Key.Enter);
    }

    [Fact]
    public void Rename_in_the_browser_is_hosted_in_its_tab_and_a_refused_name_is_asked_again_in_it()
    {
        string folder = NewFolder(("a.txt", "one"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var errors = new List<string>();
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null) { ReportError = errors.Add };
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                DialogScope scope = DialogScope.Of(browser)!;
                browser.Reveal(Path.Combine(folder, "a.txt"));
                Assert.Equal("a.txt", browser.List.Current?.Name);

                Press(app, Key.R.WithCtrl);
                View first = scope.TopDialog!;
                Assert.IsType<TextInputDialog>(first);
                Assert.Same(workspace, app.TopRunnableView);
                Assert.True(first.HasFocus, $"Focus is on {first.MostFocused?.GetType().Name ?? "nothing"}");

                // A name with a separator is refused: the refusal is shown, and the name is asked for again in the same tab.
                TypeAndAccept(app, first, "a/b");
                foreach (bool tick in UiScenario.Until(() => scope.TopDialog is not null && !ReferenceEquals(scope.TopDialog, first), "The name asked again")) yield return tick;
                Assert.Single(errors);
                View second = scope.TopDialog!;
                Assert.IsType<TextInputDialog>(second);
                Assert.Same(workspace, app.TopRunnableView);
                Assert.True(second.HasFocus, $"Focus is on {second.MostFocused?.GetType().Name ?? "nothing"}");

                TypeAndAccept(app, second, "renamed.txt");
                foreach (bool tick in UiScenario.Until(() => File.Exists(Path.Combine(folder, "renamed.txt")) && !scope.HasOpenDialog, "The rename")) yield return tick;
                Assert.False(File.Exists(Path.Combine(folder, "a.txt")));
                Assert.Equal("renamed.txt", browser.List.Current?.Name);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Esc_cancels_the_rename_in_its_tab_and_leaves_the_file()
    {
        string folder = NewFolder(("a.txt", "one"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var errors = new List<string>();
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null) { ReportError = errors.Add };
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                DialogScope scope = DialogScope.Of(browser)!;
                browser.Reveal(Path.Combine(folder, "a.txt"));

                Press(app, Key.R.WithCtrl);
                Assert.IsType<TextInputDialog>(scope.TopDialog);
                Press(app, Key.Esc);
                foreach (bool tick in UiScenario.Until(() => !scope.HasOpenDialog, "The dialog closed")) yield return tick;
                Assert.True(File.Exists(Path.Combine(folder, "a.txt")));
                Assert.Empty(errors);
                Assert.Same(workspace, app.TopRunnableView);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_New_prompt_has_File_or_Folder_as_its_default_by_key_and_a_button_picks_the_other_kind()
    {
        string folder = NewFolder(("a.txt", "one"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var errors = new List<string>();
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null) { ReportError = errors.Add };
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                DialogScope scope = DialogScope.Of(browser)!;

                // Ctrl+N: File is the default, so Enter opens the new file in its editor without creating it.
                Press(app, Key.N.WithCtrl);
                View file = scope.TopDialog!;
                Assert.IsType<TextInputDialog>(file);
                Assert.Equal("_File", ((TextInputDialog)file).Buttons.Single(button => button.IsDefault).Text);
                TypeAndAccept(app, file, "note.txt");
                foreach (bool tick in UiScenario.Until(() => !scope.HasOpenDialog, "The new file")) yield return tick;
                Assert.Equal(Path.Combine(folder, "note.txt"), workspace.Active!.Path);
                Assert.False(File.Exists(Path.Combine(folder, "note.txt")));

                // Ctrl+Shift+N: Folder is the default, so Enter creates the folder.
                workspace.Browse();
                Press(app, Key.N.WithCtrl.WithShift);
                View folderDialog = scope.TopDialog!;
                Assert.Equal("F_older", ((TextInputDialog)folderDialog).Buttons.Single(button => button.IsDefault).Text);
                TypeAndAccept(app, folderDialog, "newdir");
                foreach (bool tick in UiScenario.Until(() => Directory.Exists(Path.Combine(folder, "newdir")) && !scope.HasOpenDialog, "The folder")) yield return tick;

                // Pressing the Folder button picks Folder whatever the default is: the folder is created.
                workspace.Browse();
                Press(app, Key.N.WithCtrl);
                View byButton = scope.TopDialog!;
                TextField field = Descendants(byButton).OfType<TextField>().Single();
                field.Text = "clicked";
                ((TextInputDialog)byButton).Buttons.Single(button => button.Text == "F_older").InvokeCommand(Command.Accept);
                foreach (bool tick in UiScenario.Until(() => Directory.Exists(Path.Combine(folder, "clicked")) && !scope.HasOpenDialog, "The folder by button")) yield return tick;
                Assert.Empty(errors);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Switching_to_a_document_and_back_keeps_the_rename_question_open_in_the_browser()
    {
        string folder = NewFolder(("a.txt", "one"), ("doc.txt", "two"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(Path.Combine(folder, "doc.txt")));
                IEditorSession document = workspace.Sessions[0];
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                DialogScope scope = DialogScope.Of(browser)!;
                browser.Reveal(Path.Combine(folder, "a.txt"));

                Press(app, Key.R.WithCtrl);
                View dialog = scope.TopDialog!;

                // Ctrl+PgDn shows the document: the browser is hidden with its question, which stays open.
                Press(app, Key.PageDown.WithCtrl);
                Assert.Same(document, workspace.Active);
                Assert.False(browser.Visible);
                Assert.True(scope.HasOpenDialog);

                // Ctrl+PgUp shows the browser again: the same question is open, with the focus in it.
                Press(app, Key.PageUp.WithCtrl);
                Assert.Null(workspace.Active);
                Assert.True(browser.Visible);
                Assert.Same(dialog, scope.TopDialog);

                // The browser takes the focus when it is shown; the focus then goes back to the question on the next pass of the loop.
                foreach (bool tick in UiScenario.Until(() => dialog.HasFocus, "The focus in the question")) yield return tick;

                TypeAndAccept(app, dialog, "renamed.txt");
                foreach (bool tick in UiScenario.Until(() => File.Exists(Path.Combine(folder, "renamed.txt")) && !scope.HasOpenDialog, "The rename")) yield return tick;
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_copy_conflict_question_is_hosted_over_the_browser_and_answering_it_continues_the_job()
    {
        string folder = NewFolder(("a.txt", "one"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var answers = new List<ConflictAnswer>();
            JobFunc job = (_, host, _, token) =>
            {
                var conflict = new FileConflict("/src/a.txt", "/dest/a.txt", false, true, 1, null, 1, null);
                ConflictAnswer answer = host.Resolve(conflict);
                answers.Add(answer);
                return new FileJobResult(answer.Choice == ConflictChoice.Skip ? 0 : 1, 0, [], token.IsCancellationRequested, []);
            };
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null, job);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                DialogScope scope = DialogScope.Of(browser)!;
                Assert.True(((IBrowserHost)workspace).StartFileJob(browser, new FileJobRequest(FileJobKind.Copy, ["/src/a.txt"], "/dest")));
                foreach (bool tick in UiScenario.Until(() => scope.TopDialog is ConflictDialog, "The conflict question")) yield return tick;

                View question = scope.TopDialog!;
                Assert.Same(workspace, app.TopRunnableView);
                Assert.True(question.HasFocus, $"Focus is on {question.MostFocused?.GetType().Name ?? "nothing"}");

                // Enter picks the first choice, Skip, which the job then carries out.
                Press(app, Key.Enter);
                foreach (bool tick in UiScenario.Until(() => answers.Count == 1, "The answer")) yield return tick;
                Assert.Equal(ConflictChoice.Skip, answers[0].Choice);
                foreach (bool tick in UiScenario.Until(() => !workspace.Jobs.IsRunning, "The job")) yield return tick;
                Assert.False(scope.HasOpenDialog);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Go_to_line_in_an_editor_is_hosted_in_its_tab_and_moves_the_caret_when_answered()
    {
        string folder = NewFolder(("doc.txt", "one\ntwo\nthree"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(Path.Combine(folder, "doc.txt")));
                var view = Assert.IsType<TextEditorView>(workspace.Active!.View);
                DialogScope scope = DialogScope.Of(view)!;

                Press(app, TextEditorView.GoToLineKey);
                View question = scope.TopDialog!;
                Assert.IsType<TextInputDialog>(question);
                Assert.Same(workspace, app.TopRunnableView);

                TypeAndAccept(app, question, "3");
                foreach (bool tick in UiScenario.Until(() => !scope.HasOpenDialog, "The dialog closed")) yield return tick;
                Assert.Equal(3, view.Area.Document!.GetLocation(view.Area.CaretOffset).Line);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Markdown_replace_from_read_mode_edits_source_and_shares_wrap_with_text_tabs()
    {
        string folder = NewFolder(("doc.md", "**one** two one"), ("other.txt", "example"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new Mdedit.Tui.MarkdownEditorFactory(), new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                string path = Path.Combine(folder, "doc.md");
                Assert.True(workspace.Open(path));
                yield return true;
                var scope = DialogScope.Of(workspace.Active!.View)!;
                Press(app, Key.W.WithAlt);
                Assert.False(ReadingPreferences.For(app).Wrap);
                Press(app, Key.F.WithCtrl);
                foreach (char c in "one") Press(app, new Key(c));
                Press(app, Key.R.WithCtrl);
                Assert.Equal("Replace", scope.TopDialog?.Title);
                Press(app, Key.Enter);
                foreach (bool tick in UiScenario.Until(() => scope.TopDialog is TextInputDialog, "Replace with")) yield return tick;
                TypeAndAccept(app, scope.TopDialog!, "1");
                foreach (bool tick in UiScenario.Until(() => !scope.HasOpenDialog, "Replace finished")) yield return tick;
                Press(app, Key.Esc);
                Press(app, Key.Esc);
                Press(app, Key.S.WithCtrl);
                foreach (bool tick in UiScenario.Until(() => !workspace.Active!.IsDirty, "Save Markdown")) yield return tick;
                Assert.Equal("**1** two one", File.ReadAllText(path));
                Assert.True(workspace.Open(Path.Combine(folder, "other.txt")));
                Assert.False(Assert.IsType<TextEditorView>(workspace.Active!.View).Area.WordWrap);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Replace_in_an_editor_is_hosted_in_its_tab_and_asks_the_replacement_in_it()
    {
        string folder = NewFolder(("doc.txt", "one two one"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(Path.Combine(folder, "doc.txt")));
                var view = Assert.IsType<TextEditorView>(workspace.Active!.View);
                DialogScope scope = DialogScope.Of(view)!;
                Press(app, TextEditorView.FindKey);
                var search = view.SubViews.OfType<SearchBar>().Single();
                search.SetQuery(new SearchQuery("one", false, false, false));

                Press(app, TextEditorView.ReplaceKey);
                View choice = scope.TopDialog!;
                Assert.Equal("Replace", choice.Title);
                Assert.Same(workspace, app.TopRunnableView);

                // Replace next is the first choice: its answer asks for the replacement text, in the same tab.
                Press(app, Key.Enter);
                foreach (bool tick in UiScenario.Until(() => scope.TopDialog is not null && !ReferenceEquals(scope.TopDialog, choice), "The replacement")) yield return tick;
                View replacement = scope.TopDialog!;
                Assert.IsType<TextInputDialog>(replacement);
                Assert.Same(workspace, app.TopRunnableView);

                TypeAndAccept(app, replacement, "1");
                foreach (bool tick in UiScenario.Until(() => !scope.HasOpenDialog, "The dialog closed")) yield return tick;
                Assert.Equal("1 two one", view.Area.Text);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_change_on_disk_is_asked_in_the_editor_tab_when_the_tab_is_shown()
    {
        string folder = NewFolder(("one.txt", "first"), ("two.txt", "second"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                Assert.True(workspace.Open(Path.Combine(folder, "one.txt")));
                Assert.True(workspace.Open(Path.Combine(folder, "two.txt")));
                IEditorSession one = workspace.Sessions[0];
                File.WriteAllText(Path.Combine(folder, "one.txt"), "changed on disk");

                // Ctrl+PgUp shows the first document again, and the question about the change is asked over it.
                Press(app, Key.PageUp.WithCtrl);
                Assert.Same(one, workspace.Active);
                DialogScope scope = DialogScope.Of(one.View)!;
                View question = scope.TopDialog!;
                Assert.Equal("Changed on disk", question.Title);
                Assert.Same(workspace, app.TopRunnableView);

                // Reload is the second choice.
                Button reload = Assert.IsAssignableFrom<Dialog>(question).Buttons.Single(button => button.Text == "Reload");
                reload.InvokeCommand(Command.Accept);
                foreach (bool tick in UiScenario.Until(() => !scope.HasOpenDialog, "The dialog closed")) yield return tick;
                Assert.Equal("changed on disk", Assert.IsType<TextEditorView>(one.View).Area.Text);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_open_shell_question_is_hosted_over_the_browser_and_the_program_starts_only_after_it_closes()
    {
        string folder = NewFolder(("a.txt", "one"));
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            var errors = new List<string>();
            DialogScope? scope = null;
            bool? releasedWithDialogOpen = null;
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            var actions = new ForegroundActions(app, workspace)
            {
                ReportError = errors.Add,

                // The terminal is released when the program starts: by then the question's layer is gone. The test driver cannot release it.
                ReleaseTerminal = () =>
                {
                    releasedWithDialogOpen = scope!.HasOpenDialog;
                    throw new NotSupportedException("unsupported test driver");
                },
            };
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                scope = DialogScope.Of(browser)!;
                actions.Request(TerminalAction.OpenShell, folder, browser);
                View question = scope.TopDialog!;
                Assert.Equal("Open shell", question.Title);
                Assert.Same(workspace, app.TopRunnableView);

                // Enter picks Open, the first choice.
                Press(app, Key.Enter);
                foreach (bool tick in UiScenario.Until(() => errors.Count == 1, "The program's failure")) yield return tick;
                Assert.Equal(false, releasedWithDialogOpen);
                Assert.Contains("Could not run program", errors[0]);
                Assert.False(scope.HasOpenDialog);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
