using System.Reflection;
using System.Runtime.ExceptionServices;
using Cmdr.Tui;
using CmdrSession = Cmdr.Core.Session.Session;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cmdr.Tests;

/// <summary>
/// Lays out the main window of a session at a given size, draws it into the driver, and reads the screen back. The check runs on the
/// Terminal.Gui loop; its failures are rethrown after the application stops, so they fail the test as usual.
/// </summary>
internal static class LayoutRig
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>The window of the session at the size of the test window (120 by 40).</summary>
    public const int DefaultWidth = 120;

    /// <summary>The height of the test window (see <see cref="DefaultWidth"/>).</summary>
    public const int DefaultHeight = 40;

    /// <summary>Runs <see cref="Run(CmdrSession, int, int, Action{IApplication, MainController})"/> for a temporary session at the given size.</summary>
    public static void Run(TempSession temp, int width, int height, Action<IApplication, MainController> check) =>
        Run(temp.Session, width, height, check);

    /// <summary>Runs <see cref="Run(CmdrSession, int, int, Action{IApplication, MainController})"/> for the session at the default size.</summary>
    public static void Run(CmdrSession session, Action<IApplication, MainController> check) =>
        Run(session, DefaultWidth, DefaultHeight, check);

    /// <summary>Builds the window hosted by a fake host, lays it out at the size, activates it and runs <paramref name="check"/>.</summary>
    public static void Run(CmdrSession session, int width, int height, Action<IApplication, MainController> check)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        using var controller = new MainController(app, session, new FakeEditorHost(app));
        controller.Build();

        ExceptionDispatchInfo? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                controller.Activate();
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

    /// <summary>The graphemes of one row of the screen, joined, as drawn.</summary>
    public static string RowText(IApplication app, int row)
    {
        int width = app.Driver!.Cols;
        var text = new System.Text.StringBuilder();
        for (int column = 0; column < width; column++)
        {
            text.Append(app.Driver.Contents![row, column].Grapheme);
        }

        return text.ToString();
    }

    /// <summary>The attribute of the cell at the row and column, as drawn.</summary>
    public static Attribute? CellAttribute(IApplication app, int row, int column) => app.Driver!.Contents![row, column].Attribute;

    /// <summary>The grapheme of the cell at the row and column, as drawn.</summary>
    public static string CellText(IApplication app, int row, int column) => app.Driver!.Contents![row, column].Grapheme;

    /// <summary>A private field of the controller.</summary>
    public static T Field<T>(MainController controller, string name) =>
        (T)typeof(MainController).GetField(name, Members)!.GetValue(controller)!;

    /// <summary>Calls a private method of the controller.</summary>
    public static object? Call(MainController controller, string name, params object?[] args) =>
        typeof(MainController).GetMethod(name, Members)!.Invoke(controller, args);

    /// <summary>A left press and click at a screen position, through the application's mouse routing, as a terminal sends them.</summary>
    public static void Click(IApplication app, int x, int y)
    {
        var position = new System.Drawing.Point(x, y);
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = position });
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = position });
        app.LayoutAndDraw();
    }
}
