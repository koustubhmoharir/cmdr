using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The file path menu: the context menu (see <see cref="CommandPalette.ShowContext"/>) that copies a file's path. It has an item for each kind of
/// path (see <see cref="FilePaths.Describe"/>), in the order <c>Copy name</c>, <c>Copy relative path</c> and <c>Copy full path</c>. The labels say
/// what is copied, not the path itself, so the menu stays narrow. The relative item is left out when the relative path is the name, as for a file
/// at a repository's root. A chosen item writes its path to the terminal (OSC 52) and to the application's clipboard, and reports what it did.
/// </summary>
public static class FilePathMenu
{
    /// <summary>The message when a path is over the OSC 52 limit (see <see cref="Osc52.MaxBytes"/>).</summary>
    public const string TooLarge = "Too large to copy";

    /// <summary>The message after a copy.</summary>
    /// <param name="text">The text that was copied.</param>
    public static string Copied(string text) => $"Copied {text}";

    /// <summary>
    /// The items of the menu for a file (see <see cref="FilePaths.Describe"/> for the paths, and <see cref="Commands(IApplication, IReadOnlyList{FilePathEntry}, Action{string}, Action{string, bool})"/>
    /// for the items).
    /// </summary>
    /// <param name="app">The application, whose clipboard receives the copy.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="writeRaw">Writes a raw sequence to the terminal (the OSC 52 copy). A test replaces it to capture the sequence.</param>
    /// <param name="report">Receives the message of a copy: what was copied, or that it is too large (an error).</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<PaletteCommand> Commands(IApplication app, string path, Action<string> writeRaw, Action<string, bool> report) =>
        Commands(app, FilePaths.Describe(path, Environment.CurrentDirectory, RepoRoot.HasGitEntry), writeRaw, report);

    /// <summary>
    /// The items of the menu for the given paths, in the order name, relative path and full path. Each item copies the text of its entry. A
    /// relative entry whose text is the name's is left out: the relative path would only repeat the name.
    /// </summary>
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

        string? name = entries.FirstOrDefault(entry => entry.Kind == FilePathKind.Name)?.Text;
        return new[] { FilePathKind.Name, FilePathKind.Relative, FilePathKind.Absolute }
            .SelectMany(kind => entries.Where(entry => entry.Kind == kind))
            .Where(entry => entry.Kind != FilePathKind.Relative || entry.Text != name)
            .Select(entry => new PaletteCommand(Label(entry.Kind), () => Copy(app, entry.Text, writeRaw, report)))
            .ToArray();
    }

    // The item's name: what it copies. The path itself is not shown, so the item is short and does not read as if it copies the file.
    private static string Label(FilePathKind kind) => kind switch
    {
        FilePathKind.Name => "Copy name",
        FilePathKind.Relative => "Copy relative path",
        _ => "Copy full path",
    };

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

    /// <summary>
    /// Adds <c>Copy file path…</c> to the context menu of a hosted document's text area, for a host that offers the menu (see
    /// <see cref="IEditorHostFilePath"/>). The host is asked once the text area's menu has closed.
    /// </summary>
    /// <param name="area">The document's text area.</param>
    /// <param name="host">The editor's host.</param>
    public static void AddContextItem(TextArea area, IEditorHost host)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(host);
        if (host is not IEditorHostFilePath files) return;
        area.ContextMenu?.Root?.Add(new MenuItem(IEditorHostFilePath.CommandName, Key.Empty, () => host.App.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            files.ShowFilePathMenu();
            return false;
        })));
    }
}
