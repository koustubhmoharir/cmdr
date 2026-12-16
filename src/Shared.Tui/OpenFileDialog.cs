using System.Globalization;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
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
        using var dialog = new OpenDialog();
        Configure(dialog, fileTypes, startFolder);
        app.Run(dialog);
        return ChosenPath(dialog);
    }

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> with the file chosen, or null when it was
    /// cancelled. It is shown, set up and sized as <see cref="Ask(IApplication, IReadOnlyList{IAllowedType}, string?)"/> does; without a usable
    /// scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="from">The view that opens the dialog, such as a scoped dialog or the tab's content. May be <c>null</c>.</param>
    /// <param name="fileTypes">The file types the dialog lists, and the first one is selected.</param>
    /// <param name="startFolder">The folder the dialog starts in (see <see cref="Ask(IApplication, IReadOnlyList{IAllowedType}, string?)"/>).</param>
    /// <param name="done">Receives the file chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="from"/> is null.</exception>
    public static void Ask(IApplication app, View? from, IReadOnlyList<IAllowedType> fileTypes, string? startFolder, Action<string?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(fileTypes);
        ArgumentNullException.ThrowIfNull(done);
        var dialog = new ScopedOpenDialog();
        Configure(dialog, fileTypes, startFolder);
        DialogScope.Show(app, from, dialog, shown => done(ChosenPath(shown)));
    }

    // The file types, the folder and the picker's settings of both forms, in the order they always had.
    private static void Configure(OpenDialog dialog, IReadOnlyList<IAllowedType> fileTypes, string? startFolder)
    {
        dialog.AllowedTypes = [.. fileTypes];
        dialog.OpenMode = OpenMode.File;
        dialog.AllowsMultipleSelection = false;
        dialog.MustExist = true;
        if (startFolder is not null && Directory.Exists(startFolder))
        {
            dialog.Path = startFolder;
        }

        Setup(dialog);
    }

    private static string? ChosenPath(OpenDialog dialog)
    {
        string? path = dialog.FilePaths.FirstOrDefault();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    /// <summary>
    /// The open dialog shown in a scope. Its accept and cancel stop it through the scope when it is hosted in a tab, and as usual when it is run.
    /// </summary>
    private sealed class ScopedOpenDialog : OpenDialog, IScopedDialog
    {
        /// <inheritdoc/>
        protected override bool StopsOnFinish => true;

        /// <inheritdoc/>
        public override void RequestStop()
        {
            if (!DialogScope.Stop(this))
            {
                base.RequestStop();
            }
        }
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
