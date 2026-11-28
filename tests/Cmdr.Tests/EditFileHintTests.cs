using System.Reflection;
using System.Runtime.ExceptionServices;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;

namespace Cmdr.Tests;

/// <summary>
/// The F4 hint on the main window's bar, drawn on an 80-column screen in both modes. The bar is drawn as the terminal shows it: F4 comes
/// right after the mode key, and ^Q Quit stays at the right edge. The states are the opened file's row, which leaves room for the whole
/// bar at 80 columns; with a command focused the left part is cut at the right edge, as the bar always cuts it.
/// </summary>
[Collection("Terminal GUI")]
public sealed class EditFileHintTests
{
    private const int Width = 80;
    private const int Height = 24;
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void Run_mode_bar_at_80_columns_shows_F4_after_the_mode_key_and_Quit_at_the_right()
    {
        using TempSession temp = TempSession.Open(SessionMode.Run, Group());

        RunLaidOut(temp, (app, controller) =>
        {
            string row = ScreenRow(app, Height - 1, Width);

            Assert.Equal("+ Max  ^E Edit  F4 Edit file", row.Substring(0, "+ Max  ^E Edit  F4 Edit file".Length));
            Assert.Equal("^Q Quit", row.Substring(Width - "^Q Quit".Length));
        });
    }

    [Fact]
    public void Edit_mode_bar_at_80_columns_shows_F4_after_the_mode_key_and_Quit_at_the_right()
    {
        using TempSession temp = TempSession.Open(SessionMode.Edit, Group());

        RunLaidOut(temp, (app, controller) =>
        {
            string row = ScreenRow(app, Height - 1, Width);

            Assert.StartsWith("Enter Edit  ^N Command  ^G Group  ^S Save  ^E Run  F4 Edit file", row, StringComparison.Ordinal);
            Assert.Equal("^Q Quit", row.Substring(Width - "^Q Quit".Length));
        });
    }

    /// <summary>A group with one command: the list has a file row, a group row and a command row.</summary>
    private static GroupSpec Group() => new()
    {
        Name = "work",
        Items = { new CommandSpec { Name = "build", Program = "sh" } },
    };

    /// <summary>Focuses the opened file's row in the list, as the user would have it. Run before the loop, after Start.</summary>
    private static void FocusFileRow(MainController controller, TempSession temp)
    {
        typeof(MainController).GetMethod("FocusKey", Members)!.Invoke(controller, new object[] { temp.Session.MainSource });
        ((CommandListView)typeof(MainController).GetField("_list", Members)!.GetValue(controller)!).SetFocus();
    }

    /// <summary>One tick of the controller, which refreshes the bar as the running timer does.</summary>
    private static void Tick(MainController controller) =>
        typeof(MainController).GetMethod("OnFastTick", Members)!.Invoke(controller, null);

    /// <summary>The characters drawn on a row of the screen, left to right.</summary>
    private static string ScreenRow(IApplication app, int row, int width)
    {
        var text = new System.Text.StringBuilder();
        for (int column = 0; column < width; column++)
        {
            text.Append(app.Driver!.Contents![row, column].Grapheme);
        }

        return text.ToString();
    }

    /// <summary>Builds the controller in an 80 by 24 window and runs the check on the UI loop, as the hint-line tests do.</summary>
    private static void RunLaidOut(TempSession temp, Action<IApplication, MainController> check)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        using var controller = new MainController(app, temp.Session);
        controller.Build();
        controller.Start();
        FocusFileRow(controller, temp);

        ExceptionDispatchInfo? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                Tick(controller);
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
