using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The look shared by the config apps' dialogs: a dark neutral scheme for every dialog (message boxes, confirmations, the file dialog) and no
/// shadow under the buttons. <see cref="Apply"/> runs once, right after the application is initialised, so the look is the same in every app.
/// </summary>
public static class AppLook
{
    private static readonly Color HeaderGold = new(0xEB, 0xCB, 0x8B);
    private static readonly Color HeaderGoldDark = new(0x79, 0x55, 0x0B);

    /// <summary>Gold column names, using the terminal's background when the view inherits it.</summary>
    public static Color ColumnHeader(Color background, Attribute? terminalDefaults = null) =>
        ColorContrast.Pick(HeaderGold, HeaderGoldDark, background.A != 0 ? background : terminalDefaults?.Background ?? background);

    /// <summary>The background of the odd rows of the file dialog's table (see <see cref="Terminal.Gui.Views.FileDialogStyle.AlternateRowBackground"/>).</summary>
    public static readonly Color StripeBackground = new(0x26, 0x26, 0x26);

    /// <summary>
    /// The background of the file dialog's column headers (see <see cref="Terminal.Gui.Views.FileDialogStyle.HeaderBackground"/>): gray, so the
    /// headers never look like the selected row.
    /// </summary>
    public static readonly Color HeaderBackground = new(0x3A, 0x3A, 0x3A);

    /// <summary>
    /// The colour of the file dialog's Modified column for files written within the last day (see
    /// <see cref="Terminal.Gui.Views.FileDialogStyle.RecentlyModifiedForeground"/>). Yellow, so new files stand out in the list.
    /// </summary>
    public static readonly Color RecentlyModified = new(0xFF, 0xFF, 0x00);

    /// <summary>
    /// The scheme named "Dialog": a dark neutral background, a light foreground, and a blue focus. Built once, so it can be read without
    /// changing the process's settings.
    /// </summary>
    public static Scheme DialogScheme { get; } = new()
    {
        Normal = new Attribute(new Color(0xD0, 0xD0, 0xD0), new Color(0x1E, 0x1E, 0x1E)),
        HotNormal = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x1E, 0x1E, 0x1E), TextStyle.Underline),
        Focus = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78)),
        HotFocus = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78), TextStyle.Underline),
        Editable = new Attribute(new Color(0xE0, 0xE0, 0xE0), new Color(0x2D, 0x2D, 0x2D)),
        ReadOnly = new Attribute(new Color(0xA0, 0xA0, 0xA0), new Color(0x2D, 0x2D, 0x2D)),
        Disabled = new Attribute(new Color(0x70, 0x70, 0x70), new Color(0x1E, 0x1E, 0x1E)),
    };

    /// <summary>
    /// Applies the look to the running application: registers <see cref="DialogScheme"/> as the "Dialog" scheme and turns off the
    /// shadow under buttons. Call it once, after <c>app.Init()</c>. It changes process-wide settings, so tests must not call it.
    /// </summary>
    public static void Apply()
    {
        SchemeManager.AddScheme("Dialog", DialogScheme);
        ButtonSettings.Current = ButtonSettings.Current with { DefaultShadow = ShadowStyles.None };
    }
}
