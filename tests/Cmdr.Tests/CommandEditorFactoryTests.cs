using System.Reflection;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// cmdr's configuration as a session of an editor host (termex): which files it matches, how it opens and closes, and how the main window
/// shows as a tab. The commands are real <c>sleep</c> processes, so the tests that start them run on Linux only.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CommandEditorFactoryTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [Theory]
    [InlineData("cmdr.json", true)]
    [InlineData("CMDR.JSONC", true)]
    [InlineData("other.json", false)]
    [InlineData("cmdr.txt", false)]
    [InlineData("plain.json", false)]
    public void Matches_a_json_file_whose_schema_is_cmdrs(string name, bool expected)
    {
        using var folder = new Folder();
        string path = folder.File(name);
        File.WriteAllText(path, Contents(name));

        Assert.Equal(expected, new CommandEditorFactory().Matches(path));
    }

    /// <summary>The text of the file the matching test writes: cmdr's schema, another schema, or none.</summary>
    private static string Contents(string name) => name switch
    {
        "other.json" => "{\"$schema\": \"https://example.test/other.schema.json\", \"groups\": []}",
        "plain.json" => "{\"groups\": []}",
        _ => "{\"$schema\": \"" + CmdrConfig.SchemaUri + "\", \"groups\": []}",
    };

    [Fact]
    public void Matches_is_false_for_a_missing_file()
    {
        using var folder = new Folder();

        Assert.False(new CommandEditorFactory().Matches(folder.File("missing.json")));
    }

    [Fact]
    public void Open_gives_an_IOException_with_the_message_for_a_file_that_does_not_load()
    {
        using var folder = new Folder();
        string path = folder.File("broken.json");
        File.WriteAllText(path, "{ \"groups\": [");
        using IApplication app = Application.Create();
        app.Init("ansi");

        IOException error = Assert.Throws<IOException>(() => new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None));

        Assert.Contains(path, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_shows_the_config_without_starting_anything_or_being_dirty()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");

        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;

        Assert.Equal(path, session.Path);
        Assert.False(session.IsDirty);
        Assert.False(session.IsBusy);
        Assert.Null(session.LossWarning);
        Assert.Equal(0, session.Revision);
        Assert.Empty(session.Model.ActiveEntries);
        Assert.Equal(SessionMode.Run, session.Model.Mode);
    }

    [Fact]
    public void Create_asked_and_answered_No_gives_null_and_creates_nothing()
    {
        using var folder = new Folder();
        string path = folder.File("new.json");
        using IApplication app = Application.Create();
        app.Init("ansi");
        AnswerQuestion(app, "No");

        Assert.Null(new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.Ask));

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Create_asked_and_answered_Yes_opens_the_new_config_in_edit_mode()
    {
        using var folder = new Folder();
        string path = folder.File("new.json");
        using IApplication app = Application.Create();
        app.Init("ansi");
        AnswerQuestion(app, "Yes");

        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.Ask)!;

        Assert.Equal(SessionMode.Edit, session.Model.Mode);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Confirmed_creation_opens_the_new_config_in_edit_mode_without_the_create_question()
    {
        using var folder = new Folder();
        string path = folder.File("new.json");
        using IApplication app = Application.Create();
        app.Init("ansi");
        AnswerQuestion(app, "No");

        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, FileCreation.Confirmed)!;

        Assert.Equal(SessionMode.Edit, session.Model.Mode);
    }

    [Fact]
    public void A_running_command_keeps_running_across_deactivate_and_activate()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        try
        {
            session.Activate();
            Assert.Null(session.Model.Activate(session.Model.AllEntries));

            session.Deactivate();
            session.Activate();

            Assert.Single(session.Model.ActiveEntries);
        }
        finally
        {
            EndAll(session.Model);
        }
    }

    [Fact]
    public void Edits_and_saves_raise_Changed_and_move_the_revision()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        int changes = 0;
        session.Changed += () => changes++;

        Assert.Null(session.Model.SwitchToEdit());
        long revision = session.Revision;
        int before = changes;

        // An edit that changes no structure (a file setting) is a change too.
        session.Model.UpdateFileSettings(new FileSettings(new Dictionary<string, string?> { ["X"] = "1" }, null, null, null));

        Assert.True(session.IsDirty);
        Assert.Equal(before + 1, changes);
        Assert.Equal(revision + 1, session.Revision);

        session.Model.AddCommand(session.Model.AllGroups.Single(), new CommandSpec { Name = "b", Program = "sh" });
        Assert.Equal(before + 2, changes);
        Assert.Equal(revision + 2, session.Revision);
    }

    [Fact]
    public void Save_completes_once_with_the_result()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        var results = new List<bool>();

        session.Save(results.Add);

        Assert.Equal(new[] { true }, results);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void F4_saved_edit_loads_the_successor_in_the_same_tab_and_keeps_the_focused_row()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"), Sleeper("b"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        int changes = 0;
        session.Changed += () => changes++;
        CmdrSession before = session.Model;
        Window oldWindow = (Window)session.View.SubViews.Single();
        Focus(session, before.AllEntries.Single(entry => entry.Spec.Name == "b"));

        Assert.True(OnGlobalKey(session, Key.F4));
        Assert.Equal(path, session.Editor.Session!.Path);
        Assert.Equal(2, session.View.SubViews.Count);
        Assert.True(SaveEditor(session));

        session.Editor.Leave();

        Assert.Null(session.Editor.Session);
        Assert.NotSame(before, session.Model);
        Assert.Single(session.View.SubViews);
        Assert.NotSame(oldWindow, session.View.SubViews.Single());
        Assert.True(changes > 0);
        Assert.Equal("b", FocusedCommandName(session));
    }

    [Fact]
    public void F4_saved_edit_whose_reload_fails_shows_the_error_and_keeps_the_old_configuration()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        CmdrSession before = session.Model;
        Assert.True(OnGlobalKey(session, Key.F4));
        Assert.True(SaveEditor(session));
        File.WriteAllText(path, "{ not json");
        using var error = new AnswerDialog(app, "Configuration", "OK");

        session.Editor.Leave();

        Assert.True(error.Answered);
        Assert.Same(before, session.Model);
        Assert.Single(session.View.SubViews);
    }

    [Fact]
    public void While_the_editor_is_open_IsDirty_SavePath_Save_and_Revision_are_the_editors()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        Assert.True(OnGlobalKey(session, Key.F4));
        IEditorSession editor = session.Editor.Session!;
        long revision = session.Revision;
        Assert.False(session.IsDirty);
        Assert.Equal(path, session.SavePath);

        // A change in the editor is a change of the tab: the dirty flag, the revision and the save are the editor's.
        DirtyFirstValue(editor.View);

        Assert.True(editor.IsDirty);
        Assert.True(session.IsDirty);
        Assert.True(session.Revision > revision);
        Assert.Equal(path, session.SavePath);
        bool saved = false;
        session.Save(ok => saved = ok);
        Assert.True(saved);
        Assert.False(session.IsDirty);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Dispose_while_the_editor_is_open_is_safe()
    {
        using var folder = new Folder();
        string path = WriteConfig(folder, Sleeper("a"));
        using IApplication app = Application.Create();
        app.Init("ansi");
        var session = (CommandEditorSession)new CommandEditorFactory().Open(new FakeEditorHost(app), path, creation: FileCreation.None)!;
        Assert.True(OnGlobalKey(session, Key.F4));

        session.Dispose();

        Assert.Null(session.Editor.Session);
    }

    // Saves the open editor, and returns whether the save succeeded.
    private static bool SaveEditor(CommandEditorSession session)
    {
        bool saved = false;
        session.Editor.Session!.Save(ok => saved = ok);
        return saved;
    }

    // Makes the first value of the editor's document dirty: down to the first field, edit it, and type x.
    private static void DirtyFirstValue(View editor)
    {
        editor.NewKeyDownEvent(Key.CursorDown);
        editor.NewKeyDownEvent(Key.Enter);
        editor.NewKeyDownEvent(new Key('x'));
        editor.NewKeyDownEvent(Key.Enter);
    }

    /// <summary>
    /// Answers the next message dialog titled <paramref name="title"/> with the button labelled <paramref name="button"/>. The watch runs in the
    /// dialog's loop, so it is started before the call that shows the dialog.
    /// </summary>
    private sealed class AnswerDialog : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;

        public AnswerDialog(IApplication app, string title, string button)
        {
            _app = app;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (Answered || app.TopRunnableView is not Dialog<int> dialog || dialog.Title != title)
                {
                    return true;
                }

                Answered = true;
                dialog.Buttons.Single(b => b.Text.TrimStart('_') == button).InvokeCommand(Command.Accept);
                return false;
            });
        }

        public bool Answered { get; private set; }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }
    }

    /// <summary>Writes a configuration with one group of the commands, with cmdr's schema, into the folder.</summary>
    private static string WriteConfig(Folder folder, params CommandSpec[] commands)
    {
        string path = folder.File("cmdr.json");
        ConfigStore.Save(new CmdrConfig { Schema = CmdrConfig.SchemaUri, Groups = [new GroupSpec { Name = "g", Items = [.. commands] }] }, path);
        return path;
    }

    private static CommandSpec Sleeper(string name) => new() { Name = name, Program = "sleep", Args = new List<string> { "30" } };

    /// <summary>
    /// Presses the button <paramref name="label"/> of the first dialog that is shown, once it is shown: the question of a call that blocks in
    /// the dialog's own loop (Yes or No). The timer stops after the press.
    /// </summary>
    private static void AnswerQuestion(IApplication app, string label) =>
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not Dialog dialog)
            {
                return true;
            }

            dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);
            return false;
        });

    /// <summary>The controller of the session's window, which the session keeps in its field.</summary>
    private static MainController ControllerOf(CommandEditorSession session) =>
        (MainController)typeof(CommandEditorSession).GetField("_controller", Members)!.GetValue(session)!;

    /// <summary>Sends a key to the main window of the session, as the host's key handling would.</summary>
    private static bool OnGlobalKey(CommandEditorSession session, Key key) => ControllerOf(session).OnGlobalKey(key);

    /// <summary>Points the session's window at the row of the entry, as a list focus does.</summary>
    private static void Focus(CommandEditorSession session, object entry) =>
        typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(ControllerOf(session), [entry]);

    /// <summary>The name of the command the window's list has focused, which the window shows in its info pane.</summary>
    private static string? FocusedCommandName(CommandEditorSession session)
    {
        object? row = typeof(MainController).GetProperty("FocusedRow", Members)!.GetValue(ControllerOf(session));
        return row is CommandRow command ? command.Entry.Spec.Name : null;
    }

    private static void EndAll(CmdrSession session)
    {
        session.ForceKillAll();
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (session.ActiveEntries.Count > 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
        }
    }

    /// <summary>A temporary folder that is deleted on disposal.</summary>
    private sealed class Folder : IDisposable
    {
        private readonly string _path = Directory.CreateTempSubdirectory("cmdr-host-tests-").FullName;

        public string File(string name) => Path.Combine(_path, name);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_path, recursive: true);
            }
            catch (IOException)
            {
                // Best effort: the folder is left behind when it cannot be removed.
            }
        }
    }
}
