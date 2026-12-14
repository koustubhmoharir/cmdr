using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Tui;
using Terminal.Gui.App;

namespace Csvedit.Tui;

/// <summary>
/// Loads the files that the grid opens, and asks the questions that open them: the layout a file opens with (remembered, guessed, or
/// chosen in the Layout dialog) and the question of a new file. The grid of a file is the editor's own window.
/// </summary>
internal static class CsveditHost
{
    /// <summary>
    /// Loads a file: the file with its guessed layout, or the message to show when it cannot be opened. The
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
}
