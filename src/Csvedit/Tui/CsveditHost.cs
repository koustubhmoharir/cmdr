using Csvedit.Core.Document;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>
/// Opens files and runs the Terminal.Gui application: the grid of a file, or the recent-files picker first. Ctrl+O in the grid shows the picker
/// over the document, and a file chosen there replaces it in the same application. The terminal is released on every exit path.
/// </summary>
internal static class CsveditHost
{
    /// <summary>
    /// The file types of the picker's Open file dialog: CSV files first, then any file, since a file of another extension may still be delimited
    /// text.
    /// </summary>
    internal static readonly IReadOnlyList<IAllowedType> FileTypes =
        [new AllowedType("CSV files", [".csv", ".tsv", ".tab", ".txt"]), new AllowedTypeAny()];

    /// <summary>
    /// Runs the grid of a file until the user quits. Ctrl+O can switch to another file from <paramref name="recent"/>.
    /// </summary>
    /// <param name="file">The file to show first.</param>
    /// <param name="recent">The recent list that the picker uses, or null when there is no store location.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static void Run(OpenedCsv file, RecentFiles? recent)
    {
        ArgumentNullException.ThrowIfNull(file);

        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            RunWindows(app, file, recent);
        }
        finally
        {
            app.Dispose();
        }
    }

    /// <summary>
    /// Shows the recent-files picker, then the grid of the file chosen there. Returns without a window when the user quits the picker. The
    /// terminal is restored before this returns.
    /// </summary>
    /// <param name="recent">The recent list, or null when there is no store location.</param>
    public static void RunPicker(RecentFiles? recent)
    {
        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();

            if (StartPicker(app, recent) is { } file)
            {
                RunWindows(app, file, recent);
            }
        }
        finally
        {
            app.Dispose();
        }
    }

    /// <summary>
    /// Loads a file for the command line and the picker: the file with its guessed layout, or the message to show when it cannot be opened. The
    /// message begins with the path. A missing file, a folder, a file that cannot be read, and a file that is not CSV text (a workbook, say, or
    /// invalid UTF-8) are the errors.
    /// </summary>
    /// <param name="path">The file.</param>
    public static (OpenedCsv? Value, string? Error) TryLoad(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            return (null, $"{full}: is a directory");
        }

        if (!File.Exists(full))
        {
            return (null, $"{full}: the file does not exist");
        }

        try
        {
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            LayoutGuessResult guess = LayoutGuess.Guess(stream, full);
            return guess.Error is { } error ? (null, $"{full}: {error}") : (new OpenedCsv(full, guess), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"{full}: {ex.Message}");
        }
    }

    /// <summary>
    /// Moves a file to the front of the recent list and saves the list. Without a store location nothing is recorded. The list is loaded
    /// fresh, so that a file recorded during a session does not lose the others.
    /// </summary>
    /// <param name="loadRecent">Loads the recent list, or returns null when there is no store.</param>
    /// <param name="path">The file to record.</param>
    /// <returns>The list that was recorded into, or null when there is no store.</returns>
    internal static RecentFiles? RecordRecent(Func<RecentFiles?> loadRecent, string path)
    {
        RecentFiles? recent = loadRecent();
        if (recent is null)
        {
            return null;
        }

        recent.Add(path);
        recent.TrySave();
        return recent;
    }

    // Shows the windows of a run one after another: each window's Ctrl+O choice replaces it, and the run ends with the first window that stops
    // without a choice.
    private static void RunWindows(IApplication app, OpenedCsv first, RecentFiles? recent)
    {
        OpenedCsv? file = first;
        while (file is not null)
        {
            file = RunWindow(app, file, recent);
        }
    }

    // Runs the grid of a file, and returns the file chosen with Ctrl+O before the window stopped, or null.
    private static OpenedCsv? RunWindow(IApplication app, OpenedCsv file, RecentFiles? recent)
    {
        using var window = new MainWindow(file, () => ShowPicker(app, recent), action => app.Invoke(action));
        app.Run(window);
        return window.SwitchTo;
    }

    // The recent-files picker, as the application starts with it. Returns the file chosen, or null when the user quits it.
    private static OpenedCsv? StartPicker(IApplication app, RecentFiles? recent)
    {
        using var picker = new RecentPicker<OpenedCsv>(app, recent, TryLoad, "Recent files", CsveditHints.Picker, openFile: true, fileTypes: FileTypes, itemsName: "files", errorTitle: "Open file");
        app.Run(picker);
        return picker.Opened;
    }

    // The picker shown over a running document. Esc returns to the document; Ctrl+Q quits the application.
    private static (PickOutcome Outcome, OpenedCsv? File) ShowPicker(IApplication app, RecentFiles? recent)
    {
        using var picker = new RecentPicker<OpenedCsv>(app, recent, TryLoad, "Open file", CsveditHints.OpenPicker, openFile: true, fileTypes: FileTypes, itemsName: "files", errorTitle: "Open file");
        app.Run(picker);

        if (picker.Opened is { } file)
        {
            return (PickOutcome.Chosen, file);
        }

        return (picker.QuitRequested ? PickOutcome.Quit : PickOutcome.Back, null);
    }
}
