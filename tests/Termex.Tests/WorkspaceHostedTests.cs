using System.Reflection;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Tui;
using Csvedit.Tui;
using Logvu.Core.Config;
using Logvu.Tui;
using Mdedit.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Termex.Tests;

/// <summary>
/// cmdr and logvu configurations in the workspace, with their real factories over temp files: which editor opens a file, the question after a
/// failed open, the tab that stays alive while hidden, and the close of a tab with commands running. The configuration editor is a stand-in,
/// because the real one reads the user's settings; the logvu factory is built with a trust store of the test's own, because the public one
/// reads the user's trusted folders.
/// </summary>
public sealed class WorkspaceHostedTests
{
    // Stands for the configuration editor. Which files it matches is the real factory's rule; the tab is a plain view.
    private sealed class ConfigStandIn : IEditorFactory
    {
        public string Id => "cfg";
        public string Name => "Configuration";
        public bool Matches(string path) => new ConfigEditorFactory([]).Matches(path);
        public List<string> Opened { get; } = [];

        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            Opened.Add(path);
            return new PlainSession(path);
        }
    }

    private sealed class PlainSession(string path) : IEditorSession
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() => View.Dispose();
    }

    // A temporary folder of the test, deleted with the test.
    private sealed class TempFolder : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("termex-hosted-").FullName;

        public string Write(string name, string text)
        {
            string file = System.IO.Path.Combine(Root, name);
            File.WriteAllText(file, text);
            return file;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // Best effort: the folder is left behind when it cannot be removed.
            }
        }
    }

    private sealed class Context
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required ConfigStandIn Config { get; init; }
        public List<string> Errors { get; } = [];
    }

    private static string CmdrText => "{ \"$schema\": \"" + CmdrConfig.SchemaUri + "\", \"groups\": [] }";

    private static string LogvuText(string envScript = "") =>
        "{ \"$schema\": \"" + LogvuConfig.SchemaUri + "\"" + envScript + ", \"logsDirectory\": \".\", \"filePrefix\": \"app\", \"fileNamePattern\": \"^app[.]log$\" }";

    // The factory of logvu with the trust store and the answer of the test: a declined question, as a user who says no gives.
    private static LogEditorFactory DecliningLogvu(TrustedFolders folders)
    {
        Action<IApplication, View?, TrustQuestion, Action<bool>> declined = (_, _, _, answered) => answered(false);
        object?[] arguments = [folders, declined];
        return (LogEditorFactory)Activator.CreateInstance(
            typeof(LogEditorFactory), BindingFlags.Instance | BindingFlags.NonPublic, null, arguments, null)!;
    }

    // Runs the steps on the UI loop of a workspace over the real factories, with the given logvu factory and recent list.
    private static void Run(string folder, Func<Context, IEnumerable<bool>> steps, LogEditorFactory? logvu = null, RecentFiles? recent = null)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 30);
        var config = new ConfigStandIn();
        using var workspace = new Workspace(
            app,
            [new MarkdownEditorFactory(), new AsciidocEditorFactory(), new CommandEditorFactory(), logvu ?? new LogEditorFactory(), config, new CsvEditorFactory(), new TextEditorFactory()],
            folder,
            recent);

        // An editor question is a failure of the default rule, so it must not be asked.
        workspace.EditorPrompt = (_, _, _, _) => throw new InvalidOperationException("A question about the editor was asked.");
        var context = new Context { App = app, Workspace = workspace, Config = config };
        workspace.ReportError = context.Errors.Add;
        UiScenario.Run(app, workspace, () => steps(context));
    }

    // Presses the button of the first dialog that is shown, once it is shown. The returned flag says whether a dialog was answered.
    private static Func<bool> AnswerDialog(IApplication app, string label)
    {
        bool answered = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (answered) return false;
            if (app.TopRunnableView is not Dialog dialog) return true;
            answered = true;
            dialog.Buttons.Single(button => button.Text.Replace("_", string.Empty) == label).InvokeCommand(Command.Accept);
            return false;
        });
        return () => answered;
    }

    [Fact]
    public void A_markdown_tab_goes_to_a_line_and_a_csv_tab_does_not_so_Find_in_files_opens_them_as_it_should()
    {
        // Enter on a line row of Find in files opens the file and asks its session to go to the line when the session can (see
        // IBrowserHost.OpenFileAt). Markdown can: its window's go to line is tested in Mdedit.Tests. A CSV grid cannot, and opens as it always does.
        using var folder = new TempFolder();
        string notes = folder.Write("notes.md", "# Title\n\nsome text\nneedle here\n");
        string data = folder.Write("data.csv", "a,b\n1,2\n");
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(((IBrowserHost)c.Workspace).OpenFileAt(notes, new SearchQuery("needle", false, false, false), 4, 0));
            Assert.IsAssignableFrom<ILineNavigation>(c.Workspace.Active);
            Assert.Equal(notes, c.Workspace.Active!.Path);

            Assert.True(((IBrowserHost)c.Workspace).OpenFileAt(data, new SearchQuery("needle", false, false, false), 2, 0));
            Assert.False(c.Workspace.Active is ILineNavigation);
            Assert.Equal(data, c.Workspace.Active!.Path);
            Assert.Empty(c.Errors);
            yield break;
        }
    }

    [Fact]
    public void While_the_editor_is_open_in_a_commands_tab_another_tab_is_selected_and_the_editor_is_still_there_on_return()
    {
        using var folder = new TempFolder();
        string commands = folder.Write("commands.json", CmdrText);
        string other = folder.Write("other.json", "{ \"hello\": true }");
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(commands));
            IEditorSession tab = c.Workspace.Active!;
            Assert.True(OpenEditorInTab(tab));

            Assert.True(c.Workspace.Open(other));
            Assert.NotSame(tab, c.Workspace.Active);

            Assert.True(c.Workspace.Open(commands));
            Assert.Same(tab, c.Workspace.Active);
            Assert.Equal(2, tab.View.SubViews.Count);
            yield break;
        }
    }

    [Fact]
    public void Closing_a_commands_tab_with_an_unsaved_editor_asks_about_the_file_the_editor_saves()
    {
        using var folder = new TempFolder();
        string commands = folder.Write("commands.json", CmdrText);
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(commands));
            IEditorSession tab = c.Workspace.Active!;
            Assert.True(OpenEditorInTab(tab));

            // The schema is changed to another valid reference: the tab is dirty, and Save writes the editor's file.
            ChangeSchema(tab.View.SubViews.Last());
            Assert.True(tab.IsDirty);
            Assert.Equal(commands, tab.SavePath);

            string? question = null;
            c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (c.App.TopRunnableView is not Dialog dialog)
                {
                    return true;
                }

                question = string.Join("\n", Enumerable.Range(0, 30).Select(row => ScreenRow(c.App, row)));
                dialog.Buttons.Single(button => button.Text.Replace("_", string.Empty) == "Discard").InvokeCommand(Command.Accept);
                return false;
            });

            c.Workspace.Close(tab);

            Assert.NotNull(question);
            Assert.Contains(commands, question, StringComparison.Ordinal);
            Assert.Empty(c.Workspace.Sessions);
            yield break;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancelling_the_close_of_a_dirty_document_keeps_the_tab_usable(bool configEditor)
    {
        using var folder = new TempFolder();
        string path = configEditor ? folder.Write("commands.json", CmdrText) : folder.Write("notes.md", "# Title\n");
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(path));
            IEditorSession tab = c.Workspace.Active!;
            if (configEditor)
            {
                Assert.True(OpenEditorInTab(tab));
                ChangeSchema(tab.View.SubViews.Last());
            }
            else
            {
                tab.View.NewKeyDownEvent(Key.E.WithAlt);
                tab.View.NewKeyDownEvent(Key.X);
            }

            Assert.True(tab.IsDirty);
            int asked = 0;
            c.Workspace.ClosePrompt = _ =>
            {
                asked++;
                return 2;
            };
            c.Workspace.Close(tab);

            Assert.Equal(1, asked);
            Assert.Same(tab, c.Workspace.Active);
            Assert.True(tab.View.Enabled);
            Assert.True(tab.View.HasFocus);
            yield break;
        }
    }

    // The editor over the tab's window has the changes, or the window of cmdr itself.
    [Theory]
    [InlineData("commands.json", true)]
    [InlineData("commands.json", false)]
    [InlineData("logs.json", true)]
    public void Saving_on_the_close_of_a_dirty_configuration_saves_and_closes_the_tab(string name, bool inEditor)
    {
        using var folder = new TempFolder();
        string path = folder.Write(name, name == "logs.json" ? LogvuText() : CmdrText);
        string before = File.ReadAllText(path);
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(path));
            IEditorSession tab = c.Workspace.Active!;
            if (inEditor)
            {
                Assert.True(OpenEditorInTab(tab));
                ChangeSchema(tab.View.SubViews.Last());
            }
            else
            {
                Assert.Null(ModelOf(tab).SwitchToEdit());
                ModelOf(tab).AddGroup(null, new Cmdr.Core.Session.GroupSettings("New group", null, GroupMode.Parallel, null, null));
            }

            Assert.True(tab.IsDirty);
            c.Workspace.ClosePrompt = _ => 0;
            c.Workspace.Close(tab);

            Assert.NotEqual(before, File.ReadAllText(path));
            Assert.Empty(c.Workspace.Sessions);
            yield break;
        }
    }

    // Edits the first member of the config in its editor, the schema's reference, which makes the document dirty.
    private static void ChangeSchema(View editor)
    {
        editor.NewKeyDownEvent(Key.CursorDown);
        editor.NewKeyDownEvent(Key.Enter);
        foreach (char letter in "https://example.test/other.schema.json")
        {
            editor.NewKeyDownEvent(new Key(letter));
        }

        editor.NewKeyDownEvent(Key.Enter);
    }

    // F4 on the tab's window opens the editor in the tab, over the window: the tab then has the window and the editor.
    private static bool OpenEditorInTab(IEditorSession tab)
    {
        ((View)tab.View.SubViews.Single()).NewKeyDownEvent(Key.F4);
        return tab.View.SubViews.Count == 2;
    }

    // One row of the screen as text, after a layout (the rows are padded with spaces).
    private static string ScreenRow(IApplication app, int row)
    {
        app.LayoutAndDraw();
        return string.Concat(Enumerable.Range(0, app.Screen.Width).Select(column => app.Driver!.Contents![row, column].Grapheme));
    }

    // The session of cmdr's model behind a commands tab: the workspace shows the window, and the model runs the commands. Reached as the tests of
    // the factory reach it, since the tab's class is internal to cmdr.
    private static CmdrSession ModelOf(IEditorSession tab)
    {
        object? model = tab.GetType().GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tab);
        return (CmdrSession)model!;
    }

    [Fact]
    public void Each_schema_opens_in_its_own_editor_without_a_question_and_another_json_goes_to_the_configuration_editor()
    {
        using var folder = new TempFolder();
        string commands = folder.Write("commands.json", CmdrText);
        string logs = folder.Write("logs.json", LogvuText());
        string other = folder.Write("other.json", "{ \"hello\": true }");
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(commands));
            Assert.Contains("Commands (cmdr)", c.Workspace.Title, StringComparison.Ordinal);
            Assert.True(c.Workspace.Open(logs));
            Assert.Contains("Logs (logvu)", c.Workspace.Title, StringComparison.Ordinal);
            Assert.True(c.Workspace.Open(other));
            Assert.Contains("Configuration", c.Workspace.Title, StringComparison.Ordinal);
            Assert.Equal([other], c.Config.Opened);
            Assert.Empty(c.Errors);
            yield break;
        }
    }

    [Fact]
    public void Open_with_offers_the_default_editor_of_a_commands_config_first_then_the_others_in_registration_order()
    {
        using var folder = new TempFolder();
        string commands = folder.Write("commands.json", CmdrText);
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            IReadOnlyList<IEditorFactory>? offered = null;
            c.Workspace.EditorPrompt = (editors, _, _, _) =>
            {
                offered = editors;
                return null;
            };
            Assert.False(((IBrowserHost)c.Workspace).OpenWith(commands, null));
            Assert.Equal(["cmdr", "md", "adoc", "logvu", "cfg", "csv", "text"], offered!.Select(editor => editor.Id));
            yield break;
        }
    }

    [Fact]
    public void A_commands_config_that_does_not_load_gives_a_message_and_the_question_that_leads_to_open_with()
    {
        using var folder = new TempFolder();
        string broken = folder.Write("broken.json", "{ \"$schema\": \"" + CmdrConfig.SchemaUri + "\", \"groups\": [");
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            IReadOnlyList<IEditorFactory>? offered = null;
            c.Workspace.EditorPrompt = (editors, _, _, _) =>
            {
                offered = editors;
                return null;
            };
            Func<bool> answered = AnswerDialog(c.App, "Open with");

            Assert.False(((IBrowserHost)c.Workspace).OpenFile(broken));

            Assert.True(answered());
            Assert.Single(c.Errors);
            Assert.Contains("Malformed JSON", c.Errors[0], StringComparison.Ordinal);
            Assert.Equal("cmdr", offered![0].Id);
            yield break;
        }
    }

    [Fact]
    public void A_logvu_config_cancelled_at_the_trust_question_is_silent_and_asks_nothing_more()
    {
        using var folder = new TempFolder();
        string script = folder.Write("logs.json", LogvuText(", \"envScript\": { \"program\": \"sh\", \"args\": [\"-c\", \"true\"] }"));
        var logvu = DecliningLogvu(new TrustedFolders(System.IO.Path.Combine(folder.Root, "trusted.json")));
        Run(folder.Root, Steps, logvu);

        IEnumerable<bool> Steps(Context c)
        {
            bool shown = false;
            bool done = false;
            c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (done) return false;
                if (c.App.TopRunnableView is Dialog dialog)
                {
                    shown = true;
                    c.App.RequestStop(dialog);
                }

                return true;
            });

            Assert.False(((IBrowserHost)c.Workspace).OpenFile(script));
            done = true;

            Assert.False(shown);
            Assert.Empty(c.Errors);
            Assert.Empty(c.Workspace.Sessions);
            yield break;
        }
    }

    [Fact]
    public void A_commands_tab_that_is_hidden_keeps_its_commands_running_and_closing_it_stops_them()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var folder = new TempFolder();
        string commands = System.IO.Path.Combine(folder.Root, "commands.json");
        ConfigStore.Save(new CmdrConfig
        {
            Schema = CmdrConfig.SchemaUri,
            Groups = [new GroupSpec { Name = "g", Items = [new CommandSpec { Name = "a", Program = "sleep", Args = new List<string> { "30" } }] }],
        }, commands);
        string other = folder.Write("other.json", "{ \"hello\": true }");
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(commands));
            CmdrSession model = ModelOf(c.Workspace.Active!);
            Assert.Null(model.Activate(model.AllEntries));

            // The tab is hidden by the other tab, and its command keeps running.
            Assert.True(c.Workspace.Open(other));
            Assert.Single(model.ActiveEntries);

            // Closing it asks about the running command: Stop and wait stops it, and the close ends when it has.
            Func<bool> answered = AnswerDialog(c.App, "Stop and wait");
            c.Workspace.Close(c.Workspace.Sessions[0]);
            Assert.True(answered());
            Assert.Empty(model.ActiveEntries);
            Assert.Single(c.Workspace.Sessions);
            yield break;
        }
    }

    [Fact]
    public void Esc_in_a_commands_tab_keeps_the_tab_and_Ctrl_F4_closes_an_idle_one_without_a_question()
    {
        using var folder = new TempFolder();
        string commands = folder.Write("commands.json", CmdrText);
        Run(folder.Root, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(commands));
            IEditorSession tab = c.Workspace.Active!;

            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Same(tab, c.Workspace.Active);
            Assert.Single(c.Workspace.Sessions);

            c.App.Keyboard.RaiseKeyDownEvent(Key.F4.WithCtrl);
            Assert.Empty(c.Workspace.Sessions);
            yield break;
        }
    }

    [Fact]
    public void Opening_a_commands_and_a_logvu_config_records_both_in_the_recent_files()
    {
        using var folder = new TempFolder();
        string commands = folder.Write("commands.json", CmdrText);
        string logs = folder.Write("logs.json", LogvuText());
        RecentFiles recent = RecentFiles.Load(System.IO.Path.Combine(folder.Root, "recent.json"));
        Run(folder.Root, Steps, recent: recent);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(commands));
            Assert.True(c.Workspace.Open(logs));
            Assert.Contains(commands, recent.Files);
            Assert.Contains(logs, recent.Files);
            yield break;
        }
    }
}
