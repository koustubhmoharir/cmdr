using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>
/// Opens files and runs the Terminal.Gui application: the grid of a file, or the recent-files picker first. A file opens with its remembered
/// layout, or with its guessed layout when the guess is accepted, or after the Layout dialog when neither is. Ctrl+O in the grid shows the
/// picker over the document, and a file chosen there replaces it in the same application. The terminal is released on every exit path.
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
    /// Runs the grid of a file until the user quits. Ctrl+O can switch to another file from <paramref name="recent"/>. When the layout dialog
    /// of the file is cancelled, the application exits.
    /// </summary>
    /// <param name="file">The file to show first.</param>
    /// <param name="recent">The recent list that the picker uses, or null when there is no store location.</param>
    /// <param name="layouts">The layouts remembered, or null when there is no store location (every file is guessed again).</param>
    /// <exception cref="ArgumentNullException">An argument other than the store is <c>null</c>.</exception>
    public static void Run(OpenedCsv file, RecentFiles? recent, LayoutStore? layouts)
    {
        ArgumentNullException.ThrowIfNull(file);

        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            RunFlow(app, file, exitOnCancel: true, recent, new LayoutMemory(layouts));
        }
        finally
        {
            app.Dispose();
        }
    }

    /// <summary>
    /// The new-file flow for a path that does not exist (its folder does): asks "Create &lt;name&gt;?" (Cancel creates nothing), then opens the
    /// grid of an unsaved empty document. Nothing is written until the window's first save, which records the file in the recent list.
    /// </summary>
    /// <param name="path">The path of the file to create.</param>
    /// <param name="loadRecent">Loads the recent list, or returns null when there is no store.</param>
    /// <param name="layouts">The layouts remembered, or null when there is no store location.</param>
    /// <exception cref="ArgumentNullException">An argument other than the store is <c>null</c>.</exception>
    public static void RunNew(string path, Func<RecentFiles?> loadRecent, LayoutStore? layouts)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(loadRecent);

        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            if (!AskNewFile(app, path))
            {
                return;
            }

            OpenedCsv file = NewFile(path, onFirstSave: () => RecordRecent(loadRecent, path));
            RunFlow(app, file, exitOnCancel: false, loadRecent(), new LayoutMemory(layouts));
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
    /// <param name="layouts">The layouts remembered, or null when there is no store location.</param>
    public static void RunPicker(RecentFiles? recent, LayoutStore? layouts)
    {
        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            RunFlow(app, file: null, exitOnCancel: false, recent, new LayoutMemory(layouts));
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
    /// The file of a path that does not exist yet, as an unsaved document: UTF-8 without a byte order mark, comma-delimited (tab for <c>.tsv</c> and
    /// <c>.tab</c>), with the platform's newline, no skipped lines and no header.
    /// </summary>
    /// <param name="path">The path of the file to create.</param>
    /// <param name="onFirstSave">What follows the first successful save, or null.</param>
    internal static OpenedCsv NewFile(string path, Action? onFirstSave)
    {
        string full = System.IO.Path.GetFullPath(path);
        string extension = System.IO.Path.GetExtension(full);
        char delimiter = extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tab", StringComparison.OrdinalIgnoreCase)
            ? '\t'
            : ',';
        var layout = new CsvLayout(delimiter, 0, false, CsvEncoding.Utf8, Environment.NewLine, false);
        return new OpenedCsv(full, new LayoutGuessResult(layout, Accepted: true, Reason: null, Error: null), IsNew: true, OnFirstSave: onFirstSave);
    }

    /// <summary>The question for a path that does not exist: "Create &lt;name&gt;?" with Create as the default. True for Create.</summary>
    /// <param name="app">The running application.</param>
    /// <param name="path">The path of the file to create.</param>
    internal static bool AskNewFile(IApplication app, string path) =>
        Confirm.Choose(app, "New file", $"Create {System.IO.Path.GetFileName(path)}?", "Create", "Cancel") == 0;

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

    /// <summary>
    /// The open flow of a run, in an application that is initialised: the picker when there is no file, the layout of the file (remembered,
    /// guessed, or asked for), then its window. A window's Ctrl+O choice goes through the same steps. The run ends when a window stops without
    /// a choice (quit), when the layout of the first file is cancelled with <paramref name="exitOnCancel"/>, or when the picker is quit.
    /// A cancelled layout of a file chosen in a picker returns to the picker.
    /// </summary>
    /// <param name="app">The initialised application.</param>
    /// <param name="file">The file to open first, or null to start with the picker.</param>
    /// <param name="exitOnCancel">Whether cancelling the layout of <paramref name="file"/> ends the run (a file from the command line).</param>
    /// <param name="recent">The recent list that the pickers use, or null.</param>
    /// <param name="layouts">The remembered layouts.</param>
    internal static void RunFlow(IApplication app, OpenedCsv? file, bool exitOnCancel, RecentFiles? recent, LayoutMemory layouts)
    {
        while (true)
        {
            if (file is null)
            {
                file = StartPicker(app, recent);
                if (file is null)
                {
                    return;
                }
            }

            Opening? opening = ResolveOpening(app, file, layouts);
            if (opening is null)
            {
                if (exitOnCancel)
                {
                    return;
                }

                file = null;
                exitOnCancel = false;
                continue;
            }

            exitOnCancel = false;
            (OpenedCsv? next, bool toPicker) = RunWindow(app, opening, recent, layouts);
            if (next is null && !toPicker)
            {
                return;
            }

            // A window closed on a deleted file goes back to the picker, as at startup.
            file = next;
        }
    }

    // A file with the layout it opens with, and the frozen columns to restore.
    internal sealed record Opening(OpenedCsv File, CsvLayout Layout, int FrozenColumns);

    // The layout a file opens with: the remembered one, else the guess when it is accepted, else the one the Layout dialog gives (remembered
    // when it is chosen). Null when the dialog is cancelled, or when the chosen layout cannot be read.
    internal static Opening? ResolveOpening(IApplication app, OpenedCsv file, LayoutMemory layouts, bool throwOnError = false)
    {
        CsvLayout detected = file.Guess.Layout ?? throw new InvalidOperationException("An opened file has a layout.");

        // A new file opens with its layout (the defaults of a new file); the Layout dialog is Alt+L.
        if (file.IsNew)
        {
            return new Opening(file, detected, 0);
        }

        if (layouts.Find(file.Path) is { } stored && TryStoredLayout(file.Path, detected, stored) is { } remembered)
        {
            return new Opening(file, remembered, stored.FrozenColumns);
        }

        if (file.Guess.Accepted)
        {
            return new Opening(file, detected, 0);
        }

        var choice = LayoutDialog.Show(app, file.Path, detected.Encoding, (detected.Delimiter, detected.SkipLines, detected.HasHeader), file.Guess.Reason);
        if (choice is not { } chosen)
        {
            return null;
        }

        try
        {
            CsvLayout layout = LayoutBuilder.Build(file.Path, detected, chosen.Delimiter, chosen.SkipLines, chosen.HasHeader);
            layouts.Remember(file.Path, layout, frozenColumns: 0);
            return new Opening(file, layout, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (throwOnError) throw new IOException($"{file.Path}: {ex.Message}", ex);
            Confirm.Choose(app, "Layout", $"{file.Path}: {ex.Message}", "OK");
            return null;
        }
    }

    // The remembered layout of a file, built with the file's detected encoding and newline. Null when the file cannot be read, or the remembered
    // choices are not a layout any more (the file then goes to the guess or the dialog).
    private static CsvLayout? TryStoredLayout(string path, CsvLayout detected, StoredLayout stored)
    {
        try
        {
            return LayoutBuilder.Build(path, detected, stored.Delimiter, stored.SkipLines, stored.HasHeader);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // Runs the grid of an opened file. Returns the file chosen with Ctrl+O before the window stopped, or null; and whether the window closed on a
    // deleted file, which sends the run back to the picker.
    private static (OpenedCsv? Next, bool ToPicker) RunWindow(IApplication app, Opening opening, RecentFiles? recent, LayoutMemory layouts)
    {
        using var window = new MainWindow(
            opening.File,
            opening.Layout,
            opening.FrozenColumns,
            layouts,
            () => ShowPicker(app, recent),
            action => app.Invoke(action));
        app.Run(window);
        return (window.SwitchTo, window.ReturnToPicker);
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
