using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The Open file dialog of the config apps (cmdr, logvu, cfgedit): one file, chosen in Terminal.Gui's open dialog, filtered by file types. Ctrl+O
/// in the pickers uses it; cfgedit's schema picker uses it too, started in the document's folder.
/// </summary>
public static class OpenFileDialog
{
    /// <summary>The key hint row of the dialog: the dialog's file-list keys (see TableView_KeyDown in the fork's FileDialog).</summary>
    public const string KeyHints = "Alt+←/→ Back/Forward  ^N New folder  ^R Rename  Del Delete";

    /// <summary>
    /// Shows the dialog and returns the file chosen, or null when it was cancelled.
    /// </summary>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="fileTypes">The file types the dialog lists, and the first one is selected.</param>
    /// <param name="startFolder">
    /// The folder the dialog starts in. Null starts it in the current directory, as the pickers' Ctrl+O always has. A folder that does not exist is
    /// ignored, and the dialog starts in the current directory.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> or <paramref name="fileTypes"/> is null.</exception>
    public static string? Ask(IApplication app, IReadOnlyList<IAllowedType> fileTypes, string? startFolder = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(fileTypes);
        using var dialog = new OpenDialog
        {
            AllowedTypes = [.. fileTypes],
            OpenMode = OpenMode.File,
            AllowsMultipleSelection = false,
            MustExist = true,
        };
        if (startFolder is not null && Directory.Exists(startFolder))
        {
            dialog.Path = startFolder;
        }

        dialog.Style.KeyHints = KeyHints;
        app.Run(dialog);

        string? path = dialog.FilePaths.FirstOrDefault();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
