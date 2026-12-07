using System.Text;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The files and the runs of the window tests of the file operations (rows, saving, the unsaved-changes flow): a file is written in a folder of
/// its own, a window is run in a fresh fake application with its steps, and the documents are disposed with the fixture. The index scan and the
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

    private readonly List<string> _folders = [];
    private readonly List<CsvDocument> _documents = [];

    /// <summary>The number of times the picker (Ctrl+O) was shown by the windows of this fixture.</summary>
    public int PickerShown { get; private set; }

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
    /// <param name="onFirstSave">What follows the first successful save, or null.</param>
    public static OpenedCsv NewFile(string path, Action? onFirstSave = null) => CsveditHost.NewFile(path, onFirstSave);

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
        var window = new MainWindow(file, layout, 0, memory ?? new LayoutMemory(null), ShowPicker, queue.Post, (_, _) => () => { }, options, watchDisk: false);
        window.WriteRaw = _ => { };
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
        return new Session(screens, window);
    }

    /// <summary>The picker of Ctrl+O in these runs: it is counted, and it answers Back (the document stays).</summary>
    private (PickOutcome Outcome, OpenedCsv? File) ShowPicker()
    {
        PickerShown++;
        return (PickOutcome.Back, null);
    }

    /// <summary>A line of the window, padded to the full width.</summary>
    public static string Line(string text) => text.PadRight(Width);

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

    /// <summary>What a run produced: the screens (one before the first step and one after each step), and the window.</summary>
    internal sealed record Session(List<TerminalScreen> Screens, MainWindow Window);
}

/// <summary>Presses a button of a message box or a dialog, as a click or Enter on it does.</summary>
internal static class DialogButtons
{
    /// <summary>Presses the button with the label.</summary>
    public static void Press<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text == label).InvokeCommand(Command.Accept);
}
