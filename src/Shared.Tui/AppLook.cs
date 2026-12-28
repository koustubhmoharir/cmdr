using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The look shared by the config apps' dialogs: a dark neutral scheme for every dialog (message boxes, confirmations, the file dialog) and no
/// shadow under dialogs or buttons. <see cref="Apply"/> runs once, right after the application is initialised, so the look is the same in
/// every app. The shadows are removed when the assembly loads (see <see cref="RemoveShadows"/>).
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
    /// Applies the look to the running application: registers <see cref="DialogScheme"/> as the "Dialog" scheme. Call it once, after
    /// <c>app.Init()</c>. It changes process-wide settings, so tests must not call it.
    /// </summary>
    public static void Apply()
    {
        SchemeManager.AddScheme("Dialog", DialogScheme);
    }

    /// <summary>
    /// Turns off the shadow of every dialog, message box and button when the Shared.Tui assembly loads, so that no dialog shows a shadow
    /// or reserves the margin for one. It runs here, not in <see cref="Apply"/>, so that tests and the applications have the same dialog
    /// geometry. Terminal.Gui applies its configuration in its own module initializer, which has run by the time this one reads its
    /// settings, and nothing applies the configuration again.
    /// </summary>
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "The applications that use this library and their tests need the dialogs without shadows before the first dialog is created, so the initializer is the intended mechanism.")]
    internal static void RemoveShadows()
    {
        DialogSettings.Current = DialogSettings.Current with { DefaultShadow = ShadowStyles.None };
        ButtonSettings.Current = ButtonSettings.Current with { DefaultShadow = ShadowStyles.None };
    }

    /// <summary>
    /// Sets the keys that every application shares, when the assembly loads, so that each view is made with them. F10 opens the context menu, of
    /// the text boxes and lists of Terminal.Gui too (and the terminal's Menu key follows it). The lists, tables and text views of Terminal.Gui do not
    /// bind Ctrl+P (their emacs-style Up): it opens the command palette (see <see cref="CommandPalette"/>) wherever the focus is.
    /// </summary>
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "The keys are bound when a view is made, so they must be set before the first one.")]
    internal static void SetSharedKeys()
    {
        PopoverMenu.DefaultKey = Key.F10;
        ListView.DefaultKeyBindings?.Remove(Command.Up);
        TableView.DefaultKeyBindings?.Remove(Command.Up);
#pragma warning disable CS0618 // TextView is obsolete, and still bound by a view that uses it.
        TextView.DefaultKeyBindings?.Remove(Command.Up);
#pragma warning restore CS0618
    }
}
