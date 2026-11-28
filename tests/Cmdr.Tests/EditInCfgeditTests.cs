using System.Reflection;
using Cfgedit.Core;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// F4 in the main window: which file the hosted editor gets, what the window refuses, the save-first question, and what happens when
/// the editor returns (a successor session, a reload that fails, the selection restored). The editor and the dialogs are fakes, so no
/// editor runs and no modal dialog is shown.
/// </summary>
[Collection("Terminal GUI")]
public sealed class EditInCfgeditTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void F4_in_run_mode_edits_the_opened_file_with_cmdrs_name_schema_and_check()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, editor, dialogs);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Equal(new[] { temp.Session.ConfigPath }, editor.Paths);
        HostedEditorOptions options = Assert.Single(editor.Options);
        Assert.Equal("cmdr", options.HostName);
        Assert.Equal(new Uri(CmdrConfig.SchemaUri), options.Schema);
        Assert.IsType<CmdrConfigCheck>(Assert.Single(options.Checks));
        Assert.Null(controller.Successor);
        Assert.Empty(dialogs.Errors);
        Assert.Empty(dialogs.Questions);
    }

    [Fact]
    public void F4_on_a_base_files_row_edits_that_base_file()
    {
        if (!OperatingSystem.IsLinux()) return;

        string dir = Directory.CreateTempSubdirectory("cmdr-f4-base-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "base.json"), """{ "groups": [ { "name": "shared", "items": [ { "name": "s", "program": "p" } ] } ] }""");
            string path = Path.Combine(dir, "cmdr.json");
            File.WriteAllText(path, """{ "base": "base.json", "groups": [ { "name": "mine", "items": [ { "name": "c", "program": "p" } ] } ] }""");
            using CmdrSession session = CmdrSession.Load(path, SessionMode.Run);
            using IApplication app = Application.Create();
            app.Init("ansi");
            var editor = new FakeEditor();
            using MainController controller = Build(app, session, editor, new FakeDialogs());
            ConfigSource baseSource = session.Sources.Single(source => source.IsBase);
            Focus(controller, baseSource);

            Assert.True(controller.OnGlobalKey(Key.F4));

            Assert.Equal(new[] { baseSource.Path }, editor.Paths);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void F4_is_refused_while_a_command_runs_and_the_editor_is_not_called()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(
            SessionMode.Run,
            new GroupSpec { Name = "g", Items = { new CommandSpec { Name = "loop", Program = "sleep", Args = new List<string> { "30" } } } });
        CommandEntry loop = temp.Session.AllEntries.Single();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        using MainController controller = Build(app, temp.Session, editor, new FakeDialogs());
        Assert.Null(temp.Session.Activate(new[] { loop }));
        WaitUntilRunning(loop);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Equal("Cannot edit the file: 1 command(s) are running or have leftover processes.", Message(controller));
        Assert.Empty(editor.Paths);
    }

    [Fact]
    public void F4_with_a_file_that_does_not_exist_yet_says_to_save_it_and_does_nothing_else()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, editor, dialogs);
        File.Delete(temp.Session.ConfigPath);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Equal("cmdr.json does not exist yet; save it first (Ctrl+S).", Message(controller));
        Assert.Empty(editor.Paths);
        Assert.Empty(dialogs.Questions);
    }

    [Fact]
    public void F4_in_edit_mode_with_unsaved_changes_asks_and_Save_saves_then_edits()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        var dialogs = new FakeDialogs { Answer = 0 };
        using MainController controller = Build(app, temp.Session, editor, dialogs);
        temp.Session.AddCommand(temp.Session.AllGroups.First(), new CommandSpec { Name = "added", Program = "sh" });
        Assert.True(temp.Session.IsDirty);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Equal(new[] { "Save changes before editing the file?" }, dialogs.Questions);
        Assert.Equal(new[] { "Save", "Cancel" }, dialogs.LastChoices);
        Assert.False(temp.Session.IsDirty);
        Assert.Contains("added", File.ReadAllText(temp.Session.ConfigPath), StringComparison.Ordinal);
        Assert.Equal(new[] { temp.Session.ConfigPath }, editor.Paths);
    }

    [Fact]
    public void F4_in_edit_mode_with_unsaved_changes_and_Cancel_does_nothing()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        var dialogs = new FakeDialogs { Answer = 1 };
        using MainController controller = Build(app, temp.Session, editor, dialogs);
        temp.Session.AddCommand(temp.Session.AllGroups.First(), new CommandSpec { Name = "added", Program = "sh" });

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Single(dialogs.Questions);
        Assert.Empty(editor.Paths);
        Assert.True(temp.Session.IsDirty);
        Assert.False(File.ReadAllText(temp.Session.ConfigPath).Contains("added", StringComparison.Ordinal));
    }

    [Fact]
    public void F4_with_unsaved_changes_in_run_mode_asks_too_because_a_reload_would_discard_them()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        var dialogs = new FakeDialogs { Answer = null };
        using MainController controller = Build(app, temp.Session, editor, dialogs);
        temp.Session.AddCommand(temp.Session.AllGroups.First(), new CommandSpec { Name = "added", Program = "sh" });
        temp.Session.SwitchToRun();

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Single(dialogs.Questions);
        Assert.Empty(editor.Paths);
    }

    [Fact]
    public void F4_with_the_question_cancelled_does_nothing()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor();
        var dialogs = new FakeDialogs { Answer = null };
        using MainController controller = Build(app, temp.Session, editor, dialogs);
        temp.Session.AddCommand(temp.Session.AllGroups.First(), new CommandSpec { Name = "added", Program = "sh" });

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Empty(editor.Paths);
        Assert.True(temp.Session.IsDirty);
    }

    [Fact]
    public void A_save_reported_by_the_editor_hands_the_window_a_successor_with_the_new_file()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor { Saved = true, Change = path => WriteGroups(path, "fresh") };
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, editor, dialogs);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.NotNull(controller.Successor);
        using CmdrSession successor = controller.Successor!;
        Assert.Equal(new[] { "fresh" }, successor.Groups.Select(group => group.Name));
        Assert.Equal(SessionMode.Edit, successor.Mode);
        Assert.Empty(dialogs.Errors);
    }

    [Fact]
    public void A_reload_that_fails_shows_its_error_and_keeps_the_window_and_the_session()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor { Saved = true, Change = path => File.WriteAllText(path, "{ not json") };
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, editor, dialogs);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Null(controller.Successor);
        string error = Assert.Single(dialogs.Errors);
        Assert.StartsWith("Configuration: ", error, StringComparison.Ordinal);

        // The window still answers: F4 can be pressed again.
        editor.Change = null;
        editor.Saved = false;
        Assert.True(controller.OnGlobalKey(Key.F4));
        Assert.Equal(2, editor.Paths.Count);
        Assert.Null(controller.Successor);
    }

    [Fact]
    public void An_editor_that_reports_no_save_leaves_everything_as_it_was()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor { Saved = false, Change = path => WriteGroups(path, "fresh") };
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, editor, dialogs);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Null(controller.Successor);
        Assert.Empty(dialogs.Errors);
        Assert.Single(editor.Paths);
    }

    [Fact]
    public void An_editor_failure_is_shown_as_an_error_and_the_window_stays()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor { Fail = new CfgeditException("cannot read the file") };
        var dialogs = new FakeDialogs();
        using MainController controller = Build(app, temp.Session, editor, dialogs);

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.Equal(new[] { "Edit file: cannot read the file" }, dialogs.Errors);
        Assert.Null(controller.Successor);
    }

    [Fact]
    public void The_selected_command_is_selected_again_in_the_successor_by_its_names()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor { Saved = true, Change = path => ConfigStore.Save(new CmdrConfig { Groups = SampleTree.Groups().ToList() }, path) };
        using MainController controller = Build(app, temp.Session, editor, new FakeDialogs());
        Focus(controller, temp.Session.AllEntries.Single(entry => entry.Name == "m1"));

        Assert.True(controller.OnGlobalKey(Key.F4));

        Assert.NotNull(controller.Successor);
        using CmdrSession successor = controller.Successor!;
        using MainController next = Build(app, successor, new FakeEditor(), new FakeDialogs());
        next.SelectPath(controller.SuccessorSelection!);
        CommandRow row = Assert.IsType<CommandRow>(FocusedRow(next));
        Assert.Equal("m1", row.Entry.Name);
        Assert.Equal("mid", row.Entry.Group.Name);
    }

    [Fact]
    public void A_selection_whose_path_is_gone_leaves_the_focus_where_the_window_puts_it()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var editor = new FakeEditor { Saved = true, Change = path => WriteGroups(path, "fresh") };
        using MainController controller = Build(app, temp.Session, editor, new FakeDialogs());
        Focus(controller, temp.Session.AllEntries.Single(entry => entry.Name == "m1"));

        Assert.True(controller.OnGlobalKey(Key.F4));

        using CmdrSession successor = controller.Successor!;
        using MainController next = Build(app, successor, new FakeEditor(), new FakeDialogs());
        next.SelectPath(controller.SuccessorSelection!);
        GroupRow group = Assert.IsType<GroupRow>(FocusedRow(next));
        Assert.Equal("fresh", group.Group.Name);
    }

    [Fact]
    public void The_picker_F4_gives_an_existing_file_to_the_editor_and_a_missing_one_an_error()
    {
        string dir = Directory.CreateTempSubdirectory("cmdr-picker-f4-").FullName;
        try
        {
            string existing = Path.GetFullPath(Path.Combine(dir, "exists.json"));
            string missing = Path.GetFullPath(Path.Combine(dir, "missing.json"));
            File.WriteAllText(existing, "{}");
            string store = Path.Combine(dir, "recent.json");
            RecentFiles seed = RecentFiles.Load(store);
            seed.Add(missing);
            seed.Add(existing);
            seed.TrySave();

            using IApplication app = Application.Create();
            app.Init("ansi");
            var editor = new FakeEditor();
            var errors = new List<string>();
            using RecentPicker<CmdrSession> picker = TuiHost.CreatePicker(
                app,
                RecentFiles.Load(store),
                editor.Edit,
                (title, message) => errors.Add(title + ": " + message));

            // The existing file is the first row (most recent): F4 gives it to the editor, with cmdr's options, and the picker stays.
            Assert.True(picker.NewKeyDownEvent(Key.F4));
            Assert.Equal(new[] { existing }, editor.Paths);
            HostedEditorOptions options = Assert.Single(editor.Options);
            Assert.Equal("cmdr", options.HostName);
            Assert.Equal(new Uri(CmdrConfig.SchemaUri), options.Schema);
            Assert.IsType<CmdrConfigCheck>(Assert.Single(options.Checks));
            Assert.Null(picker.Opened);
            Assert.Empty(errors);

            // The second row is missing: F4 shows the error and does not call the editor.
            Assert.True(picker.NewKeyDownEvent('2'));
            Assert.True(picker.NewKeyDownEvent(Key.F4));
            Assert.Equal(new[] { $"Configuration: {missing} does not exist." }, errors);
            Assert.Single(editor.Paths);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>A window over the session with the fake editor and dialogs.</summary>
    private static MainController Build(IApplication app, CmdrSession session, FakeEditor editor, FakeDialogs dialogs)
    {
        var controller = new MainController(app, session, editor.Edit, dialogs.Dialogs);
        controller.Build();
        return controller;
    }

    /// <summary>Writes a configuration with one group of one command, as the editor would save it.</summary>
    private static void WriteGroups(string path, string groupName) =>
        ConfigStore.Save(
            new CmdrConfig { Groups = new List<GroupSpec> { new() { Name = groupName, Items = { new CommandSpec { Name = "only", Program = "sh" } } } } },
            path);

    private static void WaitUntilRunning(CommandEntry entry)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (entry.Process.Snapshot.State != ProcessState.Running && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
        }

        Assert.Equal(ProcessState.Running, entry.Process.Snapshot.State);
    }

    /// <summary>Points the panes at the row of the entry or source, as the list's focus does.</summary>
    private static void Focus(MainController controller, object key) =>
        typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(controller, new[] { key });

    private static ListRow? FocusedRow(MainController controller) =>
        (ListRow?)typeof(MainController).GetProperty("FocusedRow", Members)!.GetValue(controller);

    private static string? Message(MainController controller) =>
        (string?)typeof(MainController).GetField("_message", Members)!.GetValue(controller);

    /// <summary>The editor the window calls. It records the calls, can change the file as cfgedit would, and reports a save or fails.</summary>
    private sealed class FakeEditor
    {
        public List<string> Paths { get; } = new();

        public List<HostedEditorOptions> Options { get; } = new();

        /// <summary>Changes the file before the call returns, as the user would while editing it.</summary>
        public Action<string>? Change { get; set; }

        public bool Saved { get; set; }

        public Exception? Fail { get; set; }

        public HostedEditResult Edit(IApplication app, string path, HostedEditorOptions options)
        {
            Paths.Add(path);
            Options.Add(options);
            Change?.Invoke(path);
            if (Fail is not null)
            {
                throw Fail;
            }

            return new HostedEditResult(Saved);
        }
    }

    /// <summary>The dialogs of the edit flow: the questions asked, the errors shown, and the answer to every question.</summary>
    private sealed class FakeDialogs
    {
        public List<string> Questions { get; } = new();

        public List<string> Errors { get; } = new();

        /// <summary>The choices of the last question.</summary>
        public string[] LastChoices { get; private set; } = Array.Empty<string>();

        /// <summary>The index answered for every question, or null for cancelled.</summary>
        public int? Answer { get; init; }

        public MainController.EditDialogs Dialogs => new(Choose, ShowError);

        private int? Choose(string title, string message, string[] choices)
        {
            Questions.Add(message);
            LastChoices = choices;
            return Answer;
        }

        private void ShowError(string title, string message) => Errors.Add(title + ": " + message);
    }
}
