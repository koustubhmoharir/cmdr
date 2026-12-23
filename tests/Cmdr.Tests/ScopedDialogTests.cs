using System.Reflection;
using System.Runtime.ExceptionServices;
using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Processes;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// cmdr's dialogs in a dialog scope: the tab of a configuration is marked as the scope, as termex marks it, so the input, command, group,
/// environment script and confirmation dialogs are hosted in that tab. Answering one continues its flow, Esc cancels it, and a validation
/// error stacks over its dialog and returns the focus to it. Tab and Shift+Tab move through the input dialog's fields and then its buttons.
/// The commands are real <c>sh</c> and <c>sleep</c> processes, so the tests that start them run on Linux only.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ScopedDialogTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const int Width = 120;
    private const int Height = 40;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public void Enter_on_a_command_with_inputs_opens_the_input_dialog_in_its_tab_and_OK_starts_the_command()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var scene = new Scene(SessionMode.Run, dir => [new GroupSpec { Name = "g", Items = { PrintsTheInput(dir) } }]);
        string output = Path.Combine(scene.Dir, "out.txt");

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            scene.FocusCommand("run");
            Assert.True(scene.Controller.OnListKey(Key.Enter));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is InputDialog)) yield return tick;

            var dialog = (InputDialog)scene.Scope.TopDialog!;
            Assert.Same(scene.Root, scene.App.TopRunnableView);
            Field<TextField[]>(dialog, "_fields")[0].Text = "hello";
            Accept(dialog, "OK");

            foreach (bool tick in Until(() => File.Exists(output))) yield return tick;
            Assert.Equal("hello", File.ReadAllText(output));
            Assert.False(scene.Scope.HasOpenDialog);
        }
    }

    [Fact]
    public void Esc_cancels_the_input_dialog_in_its_tab_and_nothing_starts()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var scene = new Scene(SessionMode.Run, dir => [new GroupSpec { Name = "g", Items = { PrintsTheInput(dir) } }]);
        string output = Path.Combine(scene.Dir, "out.txt");

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            scene.FocusCommand("run");
            Assert.True(scene.Controller.OnListKey(Key.Enter));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is InputDialog)) yield return tick;

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;

            Assert.False(File.Exists(output));
            Assert.Equal(ProcessState.NotStarted, State(scene.Session.AllEntries.Single()));
            Assert.Same(scene.Root, scene.App.TopRunnableView);
        }
    }

    [Fact]
    public void Tab_in_the_input_dialog_moves_from_the_field_to_OK_and_Cancel_and_back_to_the_field()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var scene = new Scene(SessionMode.Run, dir => [new GroupSpec { Name = "g", Items = { PrintsTheInput(dir) } }]);
        string output = Path.Combine(scene.Dir, "out.txt");

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            scene.FocusCommand("run");
            Assert.True(scene.Controller.OnListKey(Key.Enter));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is InputDialog)) yield return tick;

            var dialog = (InputDialog)scene.Scope.TopDialog!;
            TextField field = Field<TextField[]>(dialog, "_fields")[0];
            Button ok = ButtonLabelled(dialog, "OK");
            Button cancel = ButtonLabelled(dialog, "Cancel");
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(field, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(ok, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(cancel, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(field, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(cancel, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(ok, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(field, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;
            Assert.False(File.Exists(output));
        }
    }

    [Fact]
    public void Tab_in_the_input_dialog_moves_through_every_field_then_the_buttons()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var scene = new Scene(SessionMode.Run, dir => [new GroupSpec { Name = "g", Items = { PrintsTwoInputs(dir) } }]);
        string output = Path.Combine(scene.Dir, "out.txt");

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            scene.FocusCommand("run");
            Assert.True(scene.Controller.OnListKey(Key.Enter));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is InputDialog)) yield return tick;

            var dialog = (InputDialog)scene.Scope.TopDialog!;
            TextField[] fields = Field<TextField[]>(dialog, "_fields");
            Button ok = ButtonLabelled(dialog, "OK");
            Button cancel = ButtonLabelled(dialog, "Cancel");
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(fields[0], scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(fields[1], scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(ok, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(cancel, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(fields[0], scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(cancel, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(ok, scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(fields[1], scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle()) yield return tick;
            Assert.Same(fields[0], scene.Root.MostFocused);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;
            Assert.False(File.Exists(output));
        }
    }

    [Fact]
    public void Add_command_opens_its_dialog_in_the_tab_and_a_validation_error_stacks_over_it()
    {
        using var scene = new Scene(SessionMode.Edit, _ => [new GroupSpec { Name = "g" }]);

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(scene.Controller.OnListKey(Key.N.WithCtrl));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is CommandDialog)) yield return tick;

            var dialog = (CommandDialog)scene.Scope.TopDialog!;
            Assert.Equal("Add command", dialog.Title);

            // The name is empty: OK shows the error over the dialog, and the dialog stays open under it.
            Accept(dialog, "OK");
            foreach (bool tick in Until(() => scene.Scope.TopDialog is not CommandDialog)) yield return tick;

            var error = (Dialog)scene.Scope.TopDialog!;
            Assert.Equal("Command", error.Title);
            Assert.True(error.HasFocus);
            Assert.True(scene.Scope.HasOpenDialog);

            // Enter closes the error, and the focus goes back into the command dialog.
            scene.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => scene.Scope.TopDialog == dialog)) yield return tick;
            Assert.True(dialog.HasFocus);

            Field<TextField>(dialog, "_name").Text = "added";
            Field<TextField>(dialog, "_program").Text = "sh";
            Accept(dialog, "OK");
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;

            Assert.Equal("added", scene.Session.AllEntries.Single().Spec.Name);
            Assert.Equal("added", ((CommandRow)Get(scene.Controller, "FocusedRow")!).Entry.Spec.Name);
        }
    }

    [Fact]
    public void The_environment_script_dialog_stacks_over_the_group_dialog_and_Esc_returns_to_it()
    {
        using var scene = new Scene(SessionMode.Edit, _ => [new GroupSpec { Name = "g" }]);

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(scene.Controller.OnListKey(Key.G.WithCtrl));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is GroupDialog)) yield return tick;

            var group = (GroupDialog)scene.Scope.TopDialog!;
            Button script = Descendants(group).OfType<Button>().Single(button => button.Text == "Env script…");
            script.InvokeCommand(Command.Accept);
            foreach (bool tick in Until(() => scene.Scope.TopDialog is EnvScriptDialog)) yield return tick;

            Assert.Equal("Environment script", ((EnvScriptDialog)scene.Scope.TopDialog!).Title);
            Assert.Same(scene.Root, scene.App.TopRunnableView);

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => scene.Scope.TopDialog == group)) yield return tick;
            Assert.True(group.HasFocus, "The focus did not come back into the group dialog.");

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;
            Assert.Empty(scene.Session.AllEntries);
        }
    }

    [Fact]
    public void Delete_asks_in_the_tab_and_Yes_deletes_the_command()
    {
        using var scene = new Scene(SessionMode.Edit, _ => [new GroupSpec { Name = "g", Items = { new CommandSpec { Name = "c", Program = "sh" } } }]);

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            scene.FocusCommand("c");
            Assert.True(scene.Controller.OnListKey(Key.Delete));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is Dialog { Title: "Delete" })) yield return tick;

            // Yes is the default button, so Enter deletes.
            scene.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;

            Assert.Empty(scene.Session.AllEntries);
        }
    }

    [Fact]
    public void Restart_asks_in_the_tab_Esc_keeps_the_command_stopped_and_Yes_starts_it()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var scene = new Scene(SessionMode.Run, _ => [new GroupSpec { Name = "g", Items = { Sleeper("c") } }]);
        CommandEntry command = scene.Session.AllEntries.Single();

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            scene.FocusCommand("c");
            Assert.True(scene.Controller.OnListKey(Key.R.WithCtrl));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is Dialog { Title: "Restart" })) yield return tick;

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;
            Assert.Equal(ProcessState.NotStarted, State(command));

            Assert.True(scene.Controller.OnListKey(Key.R.WithCtrl));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is Dialog { Title: "Restart" })) yield return tick;

            // Yes is the default button: the restart starts the command after the answer.
            scene.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in Until(() => State(command) == ProcessState.Running)) yield return tick;
            Assert.False(scene.Scope.HasOpenDialog);
        }
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_of_the_command_dialog_and_wraps()
    {
        using var scene = new Scene(SessionMode.Edit, _ => [new GroupSpec { Name = "g" }]);

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(scene.Controller.OnListKey(Key.N.WithCtrl));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is CommandDialog)) yield return tick;

            var dialog = (CommandDialog)scene.Scope.TopDialog!;

            // The stops in ring order: the fields in the order they are added, then the buttons. The stop input is disabled until the stop
            // method is Input, so it is not a stop here.
            Assert.False(Field<TextField>(dialog, "_stopInput").Enabled);
            View[] stops =
            [
                Field<DropDownList>(dialog, "_group"),
                Field<TextField>(dialog, "_name"),
                Field<TextField>(dialog, "_program"),
                Field<TextField>(dialog, "_cwd"),
                Field<TextArea>(dialog, "_description"),
                Field<TextArea>(dialog, "_env"),
                Field<TextArea>(dialog, "_args"),
                Field<OptionSelector<StopMethod>>(dialog, "_method"),
                Field<CheckBox>(dialog, "_logEnabled"),
                Field<TextField>(dialog, "_logPath"),
                Field<CheckBox>(dialog, "_detachLeftovers"),
                Field<OptionSelector<StdinMode>>(dialog, "_stdin"),
                Field<TextField>(dialog, "_readyPattern"),
                Field<TextField>(dialog, "_busyPattern"),
                Field<TextField>(dialog, "_secret"),
                .. dialog.Buttons,
            ];
            foreach (bool tick in Settle()) yield return tick;

            foreach (bool tick in TabOrder.Steps(scene.App, stops)) yield return tick;

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;
            Assert.Empty(scene.Session.AllEntries);
        }
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_of_the_group_dialog_and_wraps()
    {
        using var scene = new Scene(SessionMode.Edit, _ => [new GroupSpec { Name = "g" }]);

        scene.Run(Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(scene.Controller.OnListKey(Key.G.WithCtrl));
            foreach (bool tick in Until(() => scene.Scope.TopDialog is GroupDialog)) yield return tick;

            var dialog = (GroupDialog)scene.Scope.TopDialog!;
            Button script = Descendants(dialog).OfType<Button>().Single(button => button.Text == "Env script…");

            // The stops in ring order: the fields in the order they are added, the environment script button among them, then the buttons.
            View[] stops =
            [
                Field<DropDownList>(dialog, "_parent"),
                Field<TextField>(dialog, "_name"),
                Field<OptionSelector<GroupMode>>(dialog, "_mode"),
                Field<TextField>(dialog, "_cwd"),
                Field<TextArea>(dialog, "_description"),
                Field<TextArea>(dialog, "_env"),
                Field<CheckBox>(dialog, "_expanded"),
                script,
                Field<TextField>(dialog, "_secret"),
                .. dialog.Buttons,
            ];

            foreach (bool tick in TabOrder.Steps(scene.App, stops)) yield return tick;

            scene.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !scene.Scope.HasOpenDialog)) yield return tick;
            Assert.Empty(scene.Session.AllEntries);
        }
    }

    // A command with one input, which it writes to a file in the folder: the file exists once the command has started with a value.
    private static CommandSpec PrintsTheInput(string dir) => new()
    {
        Name = "run",
        Program = "sh",
        Args = new List<string> { "-c", "printf '%s' '${input:name}' > '" + Path.Combine(dir, "out.txt") + "'" },
    };

    // A command with two inputs, for the Tab order through two fields.
    private static CommandSpec PrintsTwoInputs(string dir) => new()
    {
        Name = "run",
        Program = "sh",
        Args = new List<string> { "-c", "printf '%s %s' '${input:a}' '${input:b}' > '" + Path.Combine(dir, "out.txt") + "'" },
    };

    private static CommandSpec Sleeper(string name) => new() { Name = name, Program = "sleep", Args = new List<string> { "30" } };

    private static ProcessState State(CommandEntry entry) => entry.Process.Snapshot.State;

    private static IEnumerable<bool> Until(Func<bool> condition)
    {
        while (!condition())
        {
            yield return true;
        }
    }

    // Presses the button of the dialog whose text, without its mnemonic underscore, is the label.
    private static void Accept<T>(Dialog<T> dialog, string label) => ButtonLabelled(dialog, label).InvokeCommand(Command.Accept);

    // The button of the dialog whose text, without its mnemonic underscore, is the label.
    private static Button ButtonLabelled<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.Replace("_", string.Empty) == label);

    // Yields three ticks: DialogScope pulls the focus back deferred, so a key's effect is seen after a few ticks.
    private static IEnumerable<bool> Settle()
    {
        yield return true;
        yield return true;
        yield return true;
    }

    private static IEnumerable<View> Descendants(View view) =>
        view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Members)!.GetValue(target)!;

    private static object? Get(object target, string name) =>
        target.GetType().GetProperty(name, Members)?.GetValue(target) ?? target.GetType().GetField(name, Members)!.GetValue(target);

    /// <summary>
    /// A cmdr configuration in a tab, as termex shows it: the session's view is marked as the dialog scope, inside a window that is run.
    /// The steps run on the application's timer, so a dialog is answered while the loop runs, as the user would answer it.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly CommandEditorSession _tab;
        private readonly Window _root;
        private readonly IApplication _app;

        public Scene(SessionMode mode, Func<string, GroupSpec[]> groups)
        {
            Dir = Directory.CreateTempSubdirectory("cmdr-scoped-dialog-").FullName;
            string path = Path.Combine(Dir, "cmdr.json");
            ConfigStore.Save(new CmdrConfig { Schema = CmdrConfig.SchemaUri, Groups = [.. groups(Dir)] }, path);

            _app = Application.Create();
            _app.Init("ansi");
            _app.Driver!.SetScreenSize(Width, Height);
            _tab = new CommandEditorSession(new FakeEditorHost(_app), CmdrSession.Load(path, mode));
            Scope = DialogScope.Mark(_tab.View);
            _root = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
            _root.Add(_tab.View);
            _tab.Activate();
        }

        public string Dir { get; }

        public IApplication App => _app;

        public Window Root => _root;

        public DialogScope Scope { get; }

        public MainController Controller => _tab.Controller;

        public CmdrSession Session => _tab.Model;

        public void FocusCommand(string name)
        {
            typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(Controller, new object[] { Session.AllEntries.Single(entry => entry.Spec.Name == name) });
            Field<CommandListView>(Controller, "_list").SetFocus();
        }

        /// <summary>Runs the steps while the tab's window runs, and rethrows what a step threw. A step that does not finish in time fails.</summary>
        public void Run(Func<IEnumerable<bool>> steps)
        {
            IEnumerator<bool> scenario = steps().GetEnumerator();
            ExceptionDispatchInfo? failure = null;
            DateTime deadline = DateTime.UtcNow + Timeout;
            _app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                try
                {
                    if (DateTime.UtcNow > deadline)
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
                    failure = ExceptionDispatchInfo.Capture(ex);
                }

                if (_app.TopRunnable is { } top && !ReferenceEquals(top, _root))
                {
                    _app.RequestStop(top);
                }

                _app.RequestStop(_root);
                return false;
            });
            _app.Run(_root);
            failure?.Throw();
        }

        public void Dispose()
        {
            Session.ForceKillAll();
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (Session.ActiveEntries.Count > 0 && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
            }

            _tab.Dispose();
            _root.Dispose();
            _app.Dispose();
            try
            {
                Directory.Delete(Dir, recursive: true);
            }
            catch (IOException)
            {
                // A process may still hold a file of the folder; the temporary folder is left to the system.
            }
        }
    }
}
