using Csvedit.Tests;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Core.Saving;
using Scratchpad.Tui;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Scratchpad.Tests;

/// <summary>The host of a tab under test: what it is asked to do is recorded.</summary>
internal sealed class FakeHost(IApplication app) : IEditorHost, IEditorHostReopen, IEditorHostFilePath
{
    public IApplication App { get; } = app;
    public List<IEditorSession> Closed { get; } = [];
    public List<string> Reopened { get; } = [];
    public int FilePathCount { get; private set; }
    public List<(string Path, string? Fragment)> Navigations { get; } = [];

    public void ShowFilePathMenu() => FilePathCount++;

    public void Browse() { }
    public void Quit() { }
    public void Close(IEditorSession session) => Closed.Add(session);
    public void Navigate(string path, string? fragment) => Navigations.Add((path, fragment));
    public void History(bool forward) { }
    public void Reopen(IEditorSession session, string editorId) => Reopened.Add(editorId);
}

/// <summary>A temporary folder of a test.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("scratchpad-").FullName;

    public string Path(string name) => System.IO.Path.Combine(Root, name);

    public string Write(string name, string text)
    {
        string file = Path(name);
        File.WriteAllText(file, text);
        return file;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind when it cannot be removed.
        }
    }
}

/// <summary>
/// One open scratchpad in a window as a tab of the workspace shows it: the session's view is a dialog scope, and the saver
/// writes a real file in the background.
/// </summary>
internal sealed class PadRig
{
    private PadRig(IApplication app, Window root, FakeHost host, IEditorSession session, string path, int width, int height)
    {
        App = app;
        Root = root;
        Host = host;
        Session = session;
        Path = path;
        Width = width;
        Height = height;
    }

    public IApplication App { get; }
    public Window Root { get; }
    public FakeHost Host { get; }
    public IEditorSession Session { get; }
    public string Path { get; }
    public int Width { get; }
    public int Height { get; }

    public PadWindow Window => (PadWindow)Session.View;
    public PadEditor Editor => Window.Editor;
    public PadCursor Cursor => Editor.Cursor;
    public Pad Pad => Editor.Pad;
    public PadSaver Saver => Window.Saver;
    public DialogScope Scope => DialogScope.Of(Window)!;

    /// <summary>A scratchpad of the given blocks.</summary>
    public static string Text(params string[] blocks) =>
        ":termex-scratchpad: 1\n:hardbreaks-option:\n\n" + string.Join("\n\n", blocks) + (blocks.Length > 0 ? "\n" : string.Empty);

    public static string Note(int x, int y, string content, string? caption = null, string more = "") =>
        $"{(caption is null ? string.Empty : $".{caption}\n")}[x={x},y={y}{more}]\n****\n{content}\n****";

    public static string Bullets(int x, int y, params string[] lines) => $"[x={x},y={y}]\n{string.Join("\n", lines)}";

    public static string Table(int x, int y, string cols, params string[] rows) =>
        $"[x={x},y={y},cols=\"{cols}\"]\n|===\n{string.Join("\n\n", rows)}\n|===";

    /// <summary>
    /// Opens the file with the given text (null: no file yet) and runs the steps on the application's loop. The session is
    /// activated, and at the end disposed.
    /// </summary>
    public static void Run(string? text, Func<PadRig, IEnumerable<bool>> steps, int width = 60, int height = 15)
    {
        using var folder = new TempFolder();
        string path = text is null ? folder.Path("pad.adoc") : folder.Write("pad.adoc", text);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeHost(app);
        IEditorSession session = new ScratchpadEditorFactory()
            .Open(host, path, text is null ? FileCreation.Confirmed : FileCreation.None)!;
        using var root = new Window { BorderStyle = Terminal.Gui.Drawing.LineStyle.None };
        session.View.Width = Dim.Fill();
        session.View.Height = Dim.Fill();
        DialogScope.Mark(session.View);
        root.Add(session.View);
        var rig = new PadRig(app, root, host, session, path, width, height);
        rig.Window.ReportsHeldKeys = true;
        try
        {
            UiScenario.Run(app, root, () => Activated(rig, steps));
        }
        finally
        {
            root.Remove(session.View);
            session.Dispose();
        }
    }

    private static IEnumerable<bool> Activated(PadRig rig, Func<PadRig, IEnumerable<bool>> steps)
    {
        rig.Session.Activate();
        rig.App.LayoutAndDraw();
        foreach (bool tick in steps(rig))
        {
            yield return tick;
        }
    }

    public void Press(params Key[] keys)
    {
        foreach (Key key in keys)
        {
            App.Keyboard.RaiseKeyDownEvent(new Key(key));
        }

        App.LayoutAndDraw();
    }

    /// <summary>An arrow as the terminal repeats it while it is held down.</summary>
    public void Hold(Key key) => Press(new Key(key) { EventType = KeyEventType.Repeat });

    /// <summary>Raises a mouse event at a canvas cell.</summary>
    public void Mouse(MouseFlags flags, int x, int y)
    {
        PadPoint origin = Window.Canvas.Origin;
        App.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(x - origin.X, y - origin.Y) });
        App.LayoutAndDraw();
    }

    /// <summary>A click as the terminal's events give it.</summary>
    public void Click(int x, int y, bool again = false)
    {
        Mouse(MouseFlags.LeftButtonPressed, x, y);
        Mouse(MouseFlags.LeftButtonReleased, x, y);
        Mouse(again ? MouseFlags.LeftButtonDoubleClicked : MouseFlags.LeftButtonClicked, x, y);
    }

    public void DoubleClick(int x, int y)
    {
        Click(x, y);
        Click(x, y, again: true);
    }

    /// <summary>A press, the motions to the given canvas cells and the release at the last.</summary>
    public void Drag(int x, int y, params (int X, int Y)[] to)
    {
        Mouse(MouseFlags.LeftButtonPressed, x, y);
        foreach ((int atX, int atY) in to)
        {
            Mouse(MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, atX, atY);
        }

        Mouse(MouseFlags.LeftButtonReleased, to[^1].X, to[^1].Y);
        Mouse(MouseFlags.LeftButtonClicked, to[^1].X, to[^1].Y);
    }

    public void Type(string text)
    {
        foreach (char c in text)
        {
            Press(c == ' ' ? Key.Space : new Key(c));
        }
    }

    public TerminalScreen Screen() => TerminalHarness.Snapshot(App, Window, Width, Height);

    public string Line(int row) => Screen().Text(row);

    /// <summary>The message line's text.</summary>
    public string MessageLine => Line(Height - 2);

    public string File() => System.IO.File.ReadAllText(Path);

    public IEnumerable<bool> Saved() =>
        UiScenario.Until(() => Saver.State == PadSaveState.Saved && System.IO.File.Exists(Path) && File() == Pad.Text, "Saving");

    /// <summary>
    /// Changes the file from outside, in one step: a check of the file that runs meanwhile would see one that is written in place empty or in part.
    /// </summary>
    public void Replace(string text)
    {
        string whole = Path + ".new";
        System.IO.File.WriteAllText(whole, text);
        System.IO.File.Move(whole, Path, overwrite: true);
    }

    /// <summary>Waits for a dialog of the tab, and gives it.</summary>
    public IEnumerable<bool> Dialog() => UiScenario.Until(() => Scope.HasOpenDialog, "A dialog of the tab");

    public IEnumerable<bool> NoDialog() => UiScenario.Until(() => !Scope.HasOpenDialog, "The end of the dialog");

    public View TopDialog => (View)Scope.TopDialog!;

    /// <summary>The labels of the buttons of the open dialog, without their mnemonic marks.</summary>
    public string[] Buttons => [.. ((Dialog)TopDialog).Buttons.Select(button => button.Text.Replace("_", string.Empty))];

    public void Answer(string label)
    {
        ((Dialog)TopDialog).Buttons[Array.IndexOf(Buttons, label)].InvokeCommand(Command.Accept);
        App.LayoutAndDraw();
    }

    /// <summary>Writes the text into the field of the open dialog and presses Enter.</summary>
    public void Enter(string text)
    {
        TextField field = TopDialog.SubViews.OfType<TextField>().Single();
        field.Text = text;
        Press(Key.Enter);
    }

    /// <summary>
    /// Presses a key that opens a modal menu or palette, and gives it the keys. Fails when nothing opens.
    /// </summary>
    public void Menu(Key opener, params Key[] keys) => Menu(() => Press(opener), keys);

    public void Menu(Action open, params Key[] keys)
    {
        using var watch = new DialogWatch(App, "A menu", top => top is CommandPaletteDialog, _ =>
        {
            foreach (Key key in keys)
            {
                App.Keyboard.RaiseKeyDownEvent(new Key(key));
            }
        });
        open();
        watch.Finish();
    }
}
