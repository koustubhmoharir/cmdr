using Terminal.Gui.App;

namespace Shared.Tui;

/// <summary>
/// The file path menu: the context menu (see <see cref="CommandPalette.ShowContext"/>) that copies a file's path. It has one item for each path of
/// the file (see <see cref="FilePaths.Describe"/>), <c>Copy docs/readme.md</c>, <c>Copy /home/me/cmdr/docs/readme.md</c> and <c>Copy readme.md</c>, and
/// the same text twice is shown once. A path that is too wide for the menu is shown cut in the middle, and the filter still matches the whole path.
/// A chosen item writes the whole path to the terminal (OSC 52) and to the application's clipboard, and reports what it did.
/// </summary>
public static class FilePathMenu
{
    /// <summary>The message when a path is over the OSC 52 limit (see <see cref="Osc52.MaxBytes"/>).</summary>
    public const string TooLarge = "Too large to copy";

    /// <summary>The message after a copy.</summary>
    /// <param name="text">The text that was copied.</param>
    public static string Copied(string text) => $"Copied {text}";

    /// <summary>
    /// The items of the menu for a file: <c>Copy</c> and a path, for each different path. The paths are relative to the outermost git repository or
    /// to the current directory, absolute, and the file's name.
    /// </summary>
    /// <param name="app">The application, whose clipboard receives the copy.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="writeRaw">Writes a raw sequence to the terminal (the OSC 52 copy). A test replaces it to capture the sequence.</param>
    /// <param name="report">Receives the message of a copy: what was copied, or that it is too large (an error).</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<PaletteCommand> Commands(IApplication app, string path, Action<string> writeRaw, Action<string, bool> report) =>
        Commands(app, FilePaths.Describe(path, Environment.CurrentDirectory, RepoRoot.HasGitEntry), writeRaw, report);

    /// <summary>The items of the menu for the given paths. The texts of the entries are what the items show, filter on and copy.</summary>
    /// <param name="app">The application, whose clipboard receives the copy.</param>
    /// <param name="entries">The paths (see <see cref="FilePaths.Describe"/>).</param>
    /// <param name="writeRaw">Writes a raw sequence to the terminal.</param>
    /// <param name="report">Receives the message of a copy.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<PaletteCommand> Commands(IApplication app, IReadOnlyList<FilePathEntry> entries, Action<string> writeRaw, Action<string, bool> report)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(writeRaw);
        ArgumentNullException.ThrowIfNull(report);

        const string verb = "Copy ";
        return entries
            .Select(entry => entry.Text)
            .Distinct()
            .Select(text => new PaletteCommand(verb + text, () => Copy(app, text, writeRaw, report))
            {
                // The verb stays and the path is cut in its middle, so both ends of the path are visible.
                Cut = (name, columns) => columns >= TextWidth.Columns(name) ? name : verb[..Math.Min(verb.Length, columns)] + FilePaths.CutMiddle(text, columns - verb.Length),
            })
            .ToArray();
    }

    /// <summary>Shows the menu for a file under an anchor.</summary>
    /// <param name="app">The application.</param>
    /// <param name="anchor">The screen area the menu opens beside, such as the file name in the title bar.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="writeRaw">Writes a raw sequence to the terminal.</param>
    /// <param name="report">Receives the message of a copy.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Show(IApplication app, System.Drawing.Rectangle anchor, string path, Action<string> writeRaw, Action<string, bool> report) =>
        CommandPalette.ShowContext(app, anchor, Commands(app, path, writeRaw, report));

    /// <summary>
    /// Copies a text: to the terminal with OSC 52 and to the application's clipboard, and reports <see cref="Copied"/>. A text over
    /// <see cref="Osc52.MaxBytes"/> is not copied, and the report is <see cref="TooLarge"/>, as an error.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="text">The text.</param>
    /// <param name="writeRaw">Writes a raw sequence to the terminal.</param>
    /// <param name="report">Receives the message and whether it is an error.</param>
    public static void Copy(IApplication app, string text, Action<string> writeRaw, Action<string, bool> report)
    {
        if (!Osc52.Fits(text))
        {
            report(TooLarge, true);
            return;
        }

        writeRaw(Osc52.Build(text));
        app.Clipboard?.TrySetClipboardData(text);
        report(Copied(text), false);
    }
}
