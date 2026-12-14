using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// Starting a command whose input has choices (<c>inputChoices</c>), in the main window: Enter lists the values in the background first
/// (the status line says so), the input dialog then opens with them, and Esc during the listing cancels the start. The programs are real
/// <c>sh</c> or <c>sleep</c> commands, so these tests run on Linux only.
/// </summary>
/// <remarks>
/// Completions reach the controller through the application's main loop, so the tests run the loop (<see cref="RunUntil"/>), and the input
/// dialog is driven from its tick: the dialog is the top runnable while it is open.
/// </remarks>
[Collection("Terminal GUI")]
public sealed class InputChoicesStartTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int Width = 120;
    private const int Height = 40;
    private const string Listing = "Listing input values…";
    private const string AlreadyListing = "Input values are already being listed for this start";
    private const string Cancelled = "Start cancelled";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public void Enter_lists_the_values_then_the_dialog_offers_them_and_the_picked_value_starts_the_command()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var s = new Setup(Lister("printf '[\"alpha\",\"beta\"]'"));
        Assert.True(s.Controller.OnListKey(Key.Enter));
        Assert.Equal(1, Preparing(s.Controller));
        Assert.Equal(ProcessState.NotStarted, State(s.Command));

        bool picked = false;
        RunUntil(s, () =>
        {
            if (s.App.TopRunnableView is InputDialog dialog)
            {
                TextField field = Field<TextField[]>(dialog, "_fields")[0];
                if (!picked)
                {
                    field.NewKeyDownEvent(Key.CursorDown);
                    Assert.Equal(new[] { "alpha", "beta" }, dialog.PopupValues);
                    field.NewKeyDownEvent(Key.CursorDown);
                    Assert.True(field.NewKeyDownEvent(Key.Enter));
                    Assert.Equal("beta", field.Text);
                    picked = true;
                }
                else
                {
                    dialog.Buttons.Single(button => button.Text.TrimStart('_') == "OK").InvokeCommand(Command.Accept);
                }

                return false;
            }

            return picked && Preparing(s.Controller) == 0 && State(s.Command) == ProcessState.Exited;
        }, "the command to exit after the dialog");

        Assert.Equal("beta", File.ReadAllText(s.OutputPath));
    }

    [Fact]
    public void Esc_during_the_listing_cancels_the_start_and_no_dialog_opens()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var s = new Setup(Lister("exec sleep 30"));
        Assert.True(s.Controller.OnListKey(Key.Enter));
        bool escaped = false;

        RunUntil(s, () =>
        {
            if (s.App.TopRunnableView is InputDialog)
            {
                Assert.Fail("The input dialog must not open after the listing was cancelled.");
            }

            if (!escaped)
            {
                s.App.LayoutAndDraw();
                if (!ScreenText(s.App).Contains(Listing, StringComparison.Ordinal))
                {
                    return false;
                }

                Assert.True(s.Controller.OnListKey(Key.Esc));
                escaped = true;
                return false;
            }

            return Preparing(s.Controller) == 0;
        }, "the listing to be cancelled");

        Assert.Equal(Cancelled, Message(s.Controller));
        Assert.Equal(ProcessState.NotStarted, State(s.Command));
        Assert.False(File.Exists(s.OutputPath));
    }

    [Fact]
    public void A_second_Enter_during_the_listing_says_so_and_Esc_then_cancels_it()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var s = new Setup(Lister("exec sleep 30"));
        Assert.True(s.Controller.OnListKey(Key.Enter));
        Assert.True(s.Controller.OnListKey(Key.Enter));
        Assert.Equal(AlreadyListing, Message(s.Controller));
        Assert.Equal(1, Preparing(s.Controller));

        bool escaped = false;
        RunUntil(s, () =>
        {
            if (!escaped)
            {
                escaped = true;
                Assert.True(s.Controller.OnListKey(Key.Esc));
                return false;
            }

            return Preparing(s.Controller) == 0;
        }, "the listing to be cancelled");

        Assert.Equal(ProcessState.NotStarted, State(s.Command));
    }

    /// <summary>The configuration of one command with one input, <c>scenario</c>, whose values come from the given program.</summary>
    private static InputChoicesSpec Lister(string shell) => new() { Program = "sh", Args = new List<string> { "-c", shell } };

    /// <summary>
    /// Runs the main loop, calling <paramref name="tick"/> every 20 ms on the UI thread, until it returns true. Fails when the loop runs past the
    /// timeout. Exceptions of the tick are rethrown after the loop stops.
    /// </summary>
    private static void RunUntil(Setup s, Func<bool> tick, string waitingFor)
    {
        ExceptionDispatchInfo? failure = null;
        DateTime deadline = DateTime.UtcNow + Timeout;
        s.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            try
            {
                if (tick())
                {
                    Stop(s);
                    return false;
                }

                if (DateTime.UtcNow >= deadline)
                {
                    Assert.Fail("Timed out waiting for " + waitingFor + ".");
                }
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
                Stop(s);
                return false;
            }

            return true;
        });
        s.App.Run(s.Controller.Window);
        failure?.Throw();
    }

    /// <summary>Stops the dialog above the main window, if any, and then the main window.</summary>
    private static void Stop(Setup s)
    {
        if (s.App.TopRunnable is { } top && !ReferenceEquals(top, s.Controller.Window))
        {
            s.App.RequestStop(top);
        }

        s.App.RequestStop(s.Controller.Window);
    }

    private static int Preparing(MainController controller) =>
        ((System.Collections.ICollection)Field<object>(controller, "_preparations")).Count;

    private static string? Message(MainController controller) => (string?)typeof(MainController).GetField("_message", Members)!.GetValue(controller);

    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Members)!.GetValue(target)!;

    private static ProcessState State(CommandEntry entry) => entry.Process.Snapshot.State;

    /// <summary>The text of every row of the screen, as the driver draws it.</summary>
    private static string ScreenText(IApplication app)
    {
        var driver = app.Driver!;
        var text = new StringBuilder();
        for (int r = 0; r < Height; r++)
        {
            for (int c = 0; c < Width; c++)
            {
                text.Append(driver.Contents![r, c].Grapheme);
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// A session with one group and one command, <c>run</c>, which prints its <c>scenario</c> input into the output file. The input's values come
    /// from <paramref name="lister"/>, and the controller is built with the command focused and the list focused.
    /// </summary>
    private sealed class Setup : IDisposable
    {
        private readonly string _dir;

        public Setup(InputChoicesSpec lister)
        {
            _dir = Directory.CreateTempSubdirectory("cmdr-input-start-").FullName;
            OutputPath = Path.Combine(_dir, "out.txt");
            string path = Path.Combine(_dir, "cmdr.json");
            var group = new GroupSpec
            {
                Name = "g",
                Items =
                {
                    new CommandSpec
                    {
                        Name = "run",
                        Program = "sh",
                        Args = new List<string> { "-c", $"printf '%s' '${{input:scenario}}' > '{OutputPath}'" },
                        InputChoices = new Dictionary<string, InputChoicesSpec> { ["scenario"] = lister },
                    },
                },
            };
            ConfigStore.Save(new CmdrConfig { Groups = new List<GroupSpec> { group } }, path);
            Session = CmdrSession.Load(path, SessionMode.Run);
            Command = Session.AllEntries.Single();

            App = Application.Create();
            App.Init("ansi");
            App.Driver!.SetScreenSize(Width, Height);
            Controller = new MainController(App, Session, new FakeEditorHost(App));
            Controller.Build();
            Controller.Activate();
            // Start runs the timers, which show the status line (the listing's text among them).
            Controller.Start();
            typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(Controller, new object[] { Command });
            Field<CommandListView>(Controller, "_list").SetFocus();
        }

        public string OutputPath { get; }

        public CmdrSession Session { get; }

        public CommandEntry Command { get; }

        public IApplication App { get; }

        public MainController Controller { get; }

        public void Dispose()
        {
            Controller.Dispose();
            App.Dispose();
            Session.ForceKillAll();
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (Session.ActiveEntries.Count > 0 && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
            }

            Session.Dispose();
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
                // Best effort: the temporary folder is left behind when it cannot be removed.
            }
        }
    }
}
