using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The shared Open file dialog: one file, chosen in the folder list of the file browser, filtered by file types. cfgedit's schema picker uses it,
/// started in the document's folder.
/// </summary>
public static class OpenFileDialog
{
    /// <summary>
    /// Shows the dialog and returns the full path of the file chosen, or null when it was cancelled.
    /// </summary>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="fileTypes">The file types the dialog offers, and the first one is selected. "All files" is offered after them.</param>
    /// <param name="startFolder">
    /// The folder the dialog starts in. Null starts it in the current directory, and so does a folder that does not exist.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> or <paramref name="fileTypes"/> is null.</exception>
    public static string? Ask(IApplication app, IReadOnlyList<IAllowedType> fileTypes, string? startFolder = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(fileTypes);
        using OpenFileView dialog = Create(app, fileTypes, startFolder);
        app.Run(dialog);
        return dialog.Result;
    }

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> with the file chosen, or null when it was
    /// cancelled. It is shown as <see cref="Ask(IApplication, IReadOnlyList{IAllowedType}, string?)"/> shows it, sized to the tab; without a usable
    /// scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="from">The view that opens the dialog, such as a scoped dialog or the tab's content. May be <c>null</c>.</param>
    /// <param name="fileTypes">The file types the dialog offers, and the first one is selected.</param>
    /// <param name="startFolder">The folder the dialog starts in (see <see cref="Ask(IApplication, IReadOnlyList{IAllowedType}, string?)"/>).</param>
    /// <param name="done">Receives the file chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="from"/> is null.</exception>
    public static void Ask(IApplication app, View? from, IReadOnlyList<IAllowedType> fileTypes, string? startFolder, Action<string?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(fileTypes);
        ArgumentNullException.ThrowIfNull(done);
        DialogScope.Show(app, from, Create(app, fileTypes, startFolder), shown => done(shown.Result));
    }

    private static OpenFileView Create(IApplication app, IReadOnlyList<IAllowedType> fileTypes, string? startFolder)
    {
        string folder = startFolder is not null && Directory.Exists(startFolder) ? startFolder : Directory.GetCurrentDirectory();
        return new OpenFileView(app, fileTypes, Path.GetFullPath(folder));
    }
}
