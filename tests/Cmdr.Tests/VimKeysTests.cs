using System.Reflection;
using System.Runtime.ExceptionServices;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cmdr.Tests;

/// <summary>
/// The vim-style keys of the list and the output pane (j, k, h, l, g, G, z and Alt+0), and the log key Ctrl+L. The keys go through the
/// application's routing in a laid-out window, as the user sends them.
/// </summary>
[Collection("Terminal GUI")]
public sealed class VimKeysTests
{
    private const int Width = 120;
    private const int Height = 40;
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>The list rows of the sample tree, all groups expanded.</summary>
    private static readonly string[] Expanded = { "top", "first", "mid", "m1", "deep", "d1", "last", "other", "oc" };

    [Fact]
    public void j_and_k_move_the_list_focus_down_and_up_as_the_arrows_do()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, Group(temp, "top"));

            Press(app, (Key)'j');
            Assert.Equal("first", FocusedName(controller));
            Press(app, Key.CursorDown);
            Assert.Equal("mid", FocusedName(controller));
            Press(app, (Key)'k');
            Assert.Equal("first", FocusedName(controller));
            Press(app, Key.CursorUp);
            Assert.Equal("top", FocusedName(controller));
        });
    }

    [Fact]
    public void g_and_G_go_to_the_first_and_the_last_row_of_the_list_as_Home_and_End_do()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, Group(temp, "top"));

            // The first row of the list is the opened file's row, as Home takes it.
            string first = temp.Session.MainSource.DisplayPath;
            Press(app, Key.G.WithShift);
            Assert.Equal("oc", FocusedName(controller));
            Press(app, (Key)'g');
            Assert.Equal(first, FocusedName(controller));
            Press(app, Key.End);
            Assert.Equal("oc", FocusedName(controller));
            Press(app, Key.Home);
            Assert.Equal(first, FocusedName(controller));
        });
    }

    [Fact]
    public void h_and_l_collapse_and_expand_the_focused_header_as_Left_and_Right_do()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, Group(temp, "top"));

            Press(app, (Key)'h');
            Assert.Equal(new[] { "top", "other", "oc" }, Names(controller));
            Press(app, (Key)'l');
            Assert.Equal(Expanded, Names(controller));
            Assert.Equal("top", FocusedName(controller));

            // A command in an expanded group: h collapses the group and the focus moves to its header.
            Focus(controller, Command(temp, "first"));
            Press(app, (Key)'h');
            Assert.Equal(new[] { "top", "other", "oc" }, Names(controller));
            Assert.Equal("top", FocusedName(controller));
        });
    }

    [Fact]
    public void z_folds_the_focused_group_and_on_a_command_folds_its_group()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, Group(temp, "top"));

            Press(app, (Key)'z');
            Assert.Equal(new[] { "top", "other", "oc" }, Names(controller));
            Press(app, (Key)'z');
            Assert.Equal(Expanded, Names(controller));

            Focus(controller, Command(temp, "first"));
            Press(app, (Key)'z');
            Assert.Equal(new[] { "top", "other", "oc" }, Names(controller));
            Assert.Equal("top", FocusedName(controller));
        });
    }

    [Fact]
    public void Alt_0_collapses_every_group_when_one_is_expanded_and_expands_them_all_when_none_is()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, Group(temp, "top"));

            Press(app, Key.D0.WithAlt);
            Assert.Equal(new[] { "top", "other" }, Names(controller));
            Assert.Equal("top", FocusedName(controller));

            Press(app, Key.D0.WithAlt);
            Assert.Equal(Expanded, Names(controller));
        });
    }

    [Fact]
    public void Ctrl_L_turns_the_log_on_and_off_in_the_list_and_the_output_and_plain_l_does_not()
    {
        using TempSession temp = TempSession.Sample();
        CommandEntry first = Command(temp, "first");

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, first);
            Field<CommandListView>(controller, "_list").SetFocus();

            Press(app, (Key)'l');
            Assert.False(first.Process.Output.IsLogging);

            Press(app, Key.L.WithCtrl);
            Assert.True(first.Process.Output.IsLogging);
            Press(app, (Key)'l');
            Assert.True(first.Process.Output.IsLogging);
            Press(app, Key.L.WithCtrl);
            Assert.False(first.Process.Output.IsLogging);

            Field<OutputView>(controller, "_output").SetFocus();
            Press(app, Key.L.WithCtrl);
            Assert.True(first.Process.Output.IsLogging);
            Press(app, Key.L.WithCtrl);
            Assert.False(first.Process.Output.IsLogging);
        });
    }

    [Fact]
    public void j_k_g_and_G_move_the_output_cursor_and_G_resumes_following()
    {
        using TempSession temp = TempSession.Sample();
        Command(temp, "first").Process.Output.WriteStdOut("one\ntwo\nthree\n");

        RunLaidOut(temp, (app, controller) =>
        {
            Focus(controller, Command(temp, "first"));
            OutputView output = Field<OutputView>(controller, "_output");
            output.SetFocus();
            app.LayoutAndDraw();

            Press(app, (Key)'g');
            Assert.False(OutputFlag(output, "_following"));
            Assert.Equal(0L, OutputLine(output));

            Press(app, (Key)'j');
            Assert.Equal(1L, OutputLine(output));
            Press(app, (Key)'k');
            Assert.Equal(0L, OutputLine(output));

            Press(app, Key.G.WithShift);
            Assert.True(OutputFlag(output, "_following"));
        });
    }

    /// <summary>The group of the session with the name.</summary>
    private static GroupEntry Group(TempSession temp, string name) => temp.Session.AllGroups.Single(group => group.Name == name);

    /// <summary>The command of the session with the name.</summary>
    private static CommandEntry Command(TempSession temp, string name) => temp.Session.AllEntries.Single(entry => entry.Name == name);

    /// <summary>Points the list at the row of the key (a group or a command), as its focus does.</summary>
    private static void Focus(MainController controller, object key) =>
        typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(controller, new[] { key });

    /// <summary>Sends one key through the application's routing, then lays out and draws.</summary>
    private static void Press(IApplication app, Key key)
    {
        app.Keyboard.RaiseKeyDownEvent(key);
        app.LayoutAndDraw();
    }

    /// <summary>The names of the group and command rows the list shows, in order. File rows are left out.</summary>
    private static string[] Names(MainController controller)
    {
        CommandListSource source = Field<CommandListSource>(controller, "_source");
        return source.Rows.Where(row => row is not FileRow).Select(row => TreeRows.ItemOf(row).Name).ToArray();
    }

    /// <summary>The text of the focused row (its name), read from the list's selection.</summary>
    private static string? FocusedName(MainController controller)
    {
        CommandListView list = Field<CommandListView>(controller, "_list");
        CommandListSource source = Field<CommandListSource>(controller, "_source");
        int row = list.SelectedItem is { } line ? source.Lines.LineToRow(line) : -1;
        return row >= 0 ? TreeRows.SearchTextOf(source.Rows[row]) : null;
    }

    /// <summary>The absolute number of the output's cursor line, which the output keeps in its paused state.</summary>
    private static long OutputLine(OutputView output) => (long)OutputField(output, "_cursorLine");

    private static bool OutputFlag(OutputView output, string name) => (bool)OutputField(output, name);

    private static object OutputField(OutputView output, string name) =>
        typeof(OutputView).GetField(name, Members)!.GetValue(output)!;

    /// <summary>The value of a private field of the controller, read by reflection.</summary>
    private static T Field<T>(MainController controller, string name) =>
        (T)typeof(MainController).GetField(name, Members)!.GetValue(controller)!;

    /// <summary>Builds the controller over the session in a laid-out window, and runs the check on the UI loop.</summary>
    private static void RunLaidOut(TempSession temp, Action<IApplication, MainController> check)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        using var controller = new MainController(app, temp.Session, new FakeEditorHost(app));
        controller.Build();
        controller.Activate();

        ExceptionDispatchInfo? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                check(app, controller);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                app.RequestStop(controller.Window);
            }

            return false;
        });
        app.Run(controller.Window);
        failure?.Throw();
    }
}
