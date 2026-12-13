using System.Globalization;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The Open file dialog of the config apps (cmdr, logvu, cfgedit): one file, chosen in Terminal.Gui's open dialog, filtered by file types. Ctrl+O
/// in the pickers uses it, started in the folder of the selected recent file; cfgedit's schema picker uses it too, started in the document's folder.
/// </summary>
public static class OpenFileDialog
{
    /// <summary>
    /// The key hint row of the dialog: the dialog's file-list keys (see TableView_KeyDown in the fork's FileDialog). The Up button is hidden,
    /// so Up is listed as a key. It fits the 62 columns the row has in an 80-column dialog.
    /// </summary>
    public const string KeyHints = "← Up  Alt+←/→ Back/Fwd  ^N New folder  ^R Rename  Del Delete";

    // The Modified column is the third column of the files table (see FileDialog's column styles).
    private const int ModifiedColumn = 2;

    /// <summary>
    /// Shows the dialog and returns the file chosen, or null when it was cancelled.
    /// </summary>
    /// <remarks>
    /// The dialog is styled for the apps: no navigation buttons, no ".." row and no tree button, a striped table with the Modified column in the
    /// user's short date and time, and Nerd Font icons when <see cref="NerdFontDetector.Detect"/> says the font has them.
    /// </remarks>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="fileTypes">The file types the dialog lists, and the first one is selected.</param>
    /// <param name="startFolder">
    /// The folder the dialog starts in. The pickers' Ctrl+O passes the folder of the selected recent file, and null (no row selected) starts the
    /// dialog in the current directory. A folder that does not exist is ignored, and the dialog starts in the current directory.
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

        Setup(dialog);
        app.Run(dialog);

        string? path = dialog.FilePaths.FirstOrDefault();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    /// <summary>Applies the shared file picker appearance.</summary>
    public static void Setup(OpenDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        dialog.Style.ShowNavigationButtons = false;
        dialog.Style.ShowParentEntry = false;
        dialog.Style.ShowTreeToggle = false;
        dialog.Style.AlternateRowBackground = AppLook.StripeBackground;
        dialog.Style.HeaderBackground = AppLook.HeaderBackground;
        dialog.Style.TableStyle!.HeaderScheme = new Scheme
        {
            Normal = new Terminal.Gui.Drawing.Attribute(AppLook.ColumnHeader(AppLook.HeaderBackground), AppLook.HeaderBackground),
        };
        dialog.Style.ColorTypeOnly = true;
        Color name = PickerColors.Name(AppLook.DialogScheme.Normal.Background);
        dialog.Style.FilenameForeground = name;
        dialog.Style.SelectedFilenameAttribute = SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: false);
        dialog.Style.RecentlyModifiedForeground = AppLook.RecentlyModified;
        dialog.Style.SelectionGutter = true;
        dialog.Style.DateFormat = ModifiedText.Pattern(null, CultureInfo.CurrentCulture);
        dialog.Style.IconProvider.UseNerdIcons = NerdFontDetector.Detect();
        dialog.Style.TableStyle!.GetOrCreateColumnStyle(ModifiedColumn).MinWidth = ModifiedText.Width(null, CultureInfo.CurrentCulture);
        dialog.Style.KeyHints = KeyHints;
    }
}
