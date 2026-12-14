using System.Text;
using System.Text.RegularExpressions;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The files and the runs of the window tests of the file operations (rows, saving, the unsaved-changes flow): a file is written in a folder of
/// its own, a window is run in a fresh fake application with its steps, and the documents are disposed with the fixture. The window is shown in a
/// tab, as the workspace shows it: it has a <see cref="FakeEditorHost"/> and its <see cref="CsvEditorSession"/>. The index scan and the
/// background work post through a <see cref="PostQueue"/> that the test drains, so nothing depends on timing.
/// </summary>
internal sealed class WindowFixture : IDisposable
{
    /// <summary>The window's size in columns and rows, as the window's other tests use.</summary>
    internal const int Width = 60;

    /// <summary>The window's height in rows.</summary>
    internal const int Height = 10;

    /// <summary>The message line's row.</summary>
    internal const int MessageRow = 8;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // The position at the right edge of the message line, as the window draws it: the read-only mark (when the file cannot be written), then the
    // row and the column of the cursor with their counts, and the reading mark while the index scan runs. The right part takes at most half the
    // line, so a long one is cut at its right end (with an ellipsis); the part runs from its start to the end of the row.
    private static readonly Regex MessagePositionPart = new(@"(?:\[read-only\]  )?row [0-9,]+ / [0-9,]+.*$", RegexOptions.CultureInvariant);

    private readonly List<string> _folders = [];
    private readonly List<CsvDocument> _documents = [];

    /// <summary>
    /// Writes a file of the test in a folder of its own and loads it as the application does (the guessed layout). The file's text is written as
    /// given, with its line breaks.
    /// </summary>
    public OpenedCsv Opened(string name, string text)
    {
        string path = WriteFile(name, text);
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }

    /// <summary>Writes a file of the test (in its own folder) and returns its full path.</summary>
    public string WriteFile(string name, string text)
    {
        string path = NewPath(name);
        File.WriteAllText(path, text, Utf8);
        return path;
    }

    /// <summary>
    /// The full path of a file that does not exist yet, in a folder of the test (the folder exists, the file does not). The new-file document of
    /// the path is opened with <see cref="NewFile"/>.
    /// </summary>
    public string NewPath(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-window-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        return Path.Combine(dir, name);
    }

    /// <summary>The file of a path that does not exist yet, opened as the new-file flow opens it.</summary>
    /// <param name="path">The path, from <see cref="NewPath"/>.</param>
    public static OpenedCsv NewFile(string path) => CsveditHost.NewFile(path);

    /// <summary>The text of a file, as bytes decoded as UTF-8 (the files of the tests are UTF-8).</summary>
    public static string Read(string path) => File.ReadAllText(path, Utf8);

    /// <summary>Runs the window on the file's guessed layout, draining the queue until its index is complete, and the queue before each step.</summary>
    public Session Run(OpenedCsv file, PostQueue queue, DocumentOptions? options, LayoutMemory? memory, params Action<IApplication, MainWindow>[] steps) =>
        RunWith(file, file.Guess.Layout!, queue, options, memory, waitForIndex: true, drain: true, steps);

    /// <summary>
    /// Runs the window with the layout given. With <paramref name="waitForIndex"/> false the index is not drained at the start; with
    /// <paramref name="drain"/> false the queue is drained by the steps (never by the harness), so a test decides when the scan and the background
    /// work are applied.
    /// </summary>
    public Session RunWith(
        OpenedCsv file,
        CsvLayout layout,
        PostQueue queue,
        DocumentOptions? options,
        LayoutMemory? memory,
        bool waitForIndex,
        bool drain,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        // The disk is not checked on a timer here: a test calls CheckExternalChange at the step it chooses.
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, layout, 0, memory ?? new LayoutMemory(null), queue.Post, (_, _) => () => { }, options, watchDisk: false);
        host.Window = window;
        window.WriteRaw = _ => { };
        var editor = new CsvEditorSession(window, file.Path);
        editor.Activate();
        _documents.Add(window.Document);
        if (waitForIndex)
        {
            queue.WaitUntil(() => window.Document.Index.Complete);
        }

        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            Width,
            Height,
            steps.Select(step => (Action)(() =>
            {
                if (drain)
                {
                    queue.Drain();
                }

                step(app, window);
            })).ToArray());
        _documents.Add(window.Document);
        return new Session(screens, window, host, editor);
    }

    /// <summary>A line of the window, padded to the full width.</summary>
    public static string Line(string text) => text.PadRight(Width);

    /// <summary>
    /// The position part of a message line (the read-only mark and the position at its right edge), trimmed. Fails when the row has none.
    /// </summary>
    /// <param name="row">The message line's row, as <see cref="TerminalScreen.Line"/> or <see cref="TerminalScreen.Text"/> gives it.</param>
    public static string MessagePosition(string row)
    {
        Match match = MessagePositionPart.Match(row);
        Assert.True(match.Success, $"No position at the right of the message line '{row.TrimEnd()}'.");
        return match.Value.Trim();
    }

    /// <summary>
    /// The left part of a message line: the row cut where its position part starts, trimmed. Fails when the row has no position part, so that a
    /// check of the left part cannot pass without the right part being there.
    /// </summary>
    /// <param name="row">The message line's row, as <see cref="TerminalScreen.Line"/> or <see cref="TerminalScreen.Text"/> gives it.</param>
    public static string MessageLeft(string row)
    {
        Match match = MessagePositionPart.Match(row);
        Assert.True(match.Success, $"No position at the right of the message line '{row.TrimEnd()}'.");
        return row[..match.Index].TrimEnd();
    }

    /// <summary>The rows of a document, as their fields.</summary>
    public static List<string[]> Rows(CsvDocument document) =>
        Enumerable.Range(0, document.RowCount).Select(row => document.Rows.Fields(row).ToArray()).ToList();

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (CsvDocument document in _documents)
        {
            document.Dispose();
        }

        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// What a run produced: the screens (one before the first step and one after each step), the window, its host and its session (the tab the
    /// window is shown in).
    /// </summary>
    internal sealed record Session(List<TerminalScreen> Screens, MainWindow Window, FakeEditorHost Host, IEditorSession Editor);
}

/// <summary>Presses a button of a message box or a dialog, as a click or Enter on it does.</summary>
internal static class DialogButtons
{
    /// <summary>Presses the button with the label.</summary>
    public static void Press<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text == label).InvokeCommand(Command.Accept);
}
