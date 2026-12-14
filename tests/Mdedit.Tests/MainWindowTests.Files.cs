using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Tui;
using Shared.Core;
using Terminal.Gui.App;

namespace Mdedit.Tests;

/// <summary>
/// The helpers of the window tests that touch files: a file opened from given bytes in a folder of its own, a new file that does not exist
/// yet, and a window run at a width in its tab's host.
/// </summary>
public sealed partial class MainWindowTests
{
    // The row of the message line in a 40 by 12 window.
    private const int MessageRow = 10;

    // Where the right part of the message line starts: after a gap of two or more spaces, at the mode tag or the position.
    private static readonly Regex RightPartStart = new(@"\s{2,}(?=\[[a-z-]+\]|Top\b|Bot\b|All\b|\d+%|\d+:\d+|\d+ lines?\b)");

    // The left part of the message line of a window: the message or heading path, cut where the right part starts, without the padding.
    private static string MessageLeft(TerminalScreen screen, int row = MessageRow) => RightPartStart.Split(screen.Text(row), 2)[0].TrimEnd();

    // A file opened from bytes, in a new folder that the test removes afterwards. The file is opened as the host opens it.
    private OpenedFile OpenedBytes(string name, byte[] bytes)
    {
        string path = Path.Combine(NewFolder(), name);
        File.WriteAllBytes(path, bytes);
        return MdeditHost.Load(path);
    }

    // The new file at a path: unsaved and empty, as the host makes it. Its folder is the test's.
    private static OpenedFile NewFile(string path) =>
        new(path, TextFile.CreateNew(path, SourceText.Create(string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), hasBom: false)));

    // A folder of its own for a test; removed by Dispose.
    private string NewFolder()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mdedit-window-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        return dir;
    }

    // Runs the window at a size in its tab's host, shown in view mode as RunScheduled shows it. The steps get the application, for the dialogs.
    private static Session RunWith(OpenedFile file, int width, int height, params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { }, MainWindow.LargeFileBytes, display: NoLineNumbers());
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            height,
            steps.Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window, host);
    }

    // The UTF-8 bytes of a text, without a byte order mark.
    private static byte[] Bytes(string text) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
}
