using Shared.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The colours of the Tables and views outline. The section names and table headers have a bright and a dark variant, each the one that
/// contrasts more with the background it is drawn on (see <see cref="ColorContrast.Pick"/>). The selection chip of the cursor's text is
/// drawn on its own colour (see <see cref="Chip"/>).
/// </summary>
/// <remarks>
/// <para>
/// The view may use the terminal's own colours, which are the default (alpha 0). The colours are then taken from the terminal's default
/// attribute when it reported explicit ones, as <see cref="Shared.Tui.Grid.CursorRow"/> does.
/// </para>
/// </remarks>
internal static class OutlineColors
{
    private static readonly Color SectionNameBright = new(0x8F, 0xA3, 0xB8);
    private static readonly Color SectionNameDark = new(0x4F, 0x62, 0x75);

    public static Color Schema(Color background) => ColorContrast.Pick(new Color(0x8F, 0xA3, 0xB8), new Color(0x4F, 0x62, 0x75), background);
    public static Color Name(Color background) => ColorContrast.Pick(new Color(0xC2, 0xB4, 0xD8), new Color(0x69, 0x54, 0x80), background);
    public static Color ColumnName(Color background) => ColorContrast.Pick(new Color(0x9F, 0xCE, 0xAF), new Color(0x29, 0x64, 0x44), background);
    public static Color ColumnType(Color background) => ColorContrast.Pick(new Color(0x91, 0xA6, 0xB5), new Color(0x57, 0x6B, 0x79), background);

    /// <summary>
    /// The background the outline's variant colours are picked against: the normal background when it is explicit, else the terminal's default
    /// background when the terminal reported an explicit one, else the normal background as it is (unset, so the bright variant is picked).
    /// </summary>
    /// <param name="normal">The view's normal attribute.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, when it reported one.</param>
    public static Color Base(Attribute normal, Attribute? terminalDefaults)
    {
        if (normal.Background.A != 0)
        {
            return normal.Background;
        }

        if (terminalDefaults is { } defaults && defaults.Background.A != 0)
        {
            return defaults.Background;
        }

        return normal.Background;
    }

    /// <summary>
    /// The attribute of the selected text of the cursor's line: its colour as the background, with black or white text (see
    /// <see cref="SelectionColors.OnOwnColor"/>). The colour is the role's foreground when it is explicit, else the terminal's default
    /// foreground when the terminal reported both its colours explicitly. When neither is known, the text is drawn in <paramref name="focus"/>
    /// with the role's style, as the focused item of a view is.
    /// </summary>
    /// <param name="role">The attribute of the text's role on the normal background.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, when it reported one.</param>
    /// <param name="focus">The focus attribute of the view.</param>
    public static Attribute Chip(Attribute role, Attribute? terminalDefaults, Attribute focus)
    {
        if (role.Foreground.A != 0)
        {
            return SelectionColors.OnOwnColor(role.Foreground, role.Style, dimmed: false);
        }

        if (terminalDefaults is { } defaults && defaults.Foreground.A != 0 && defaults.Background.A != 0)
        {
            return SelectionColors.OnOwnColor(defaults.Foreground, role.Style, dimmed: false);
        }

        return new Attribute(focus.Foreground, focus.Background, role.Style);
    }

    /// <summary>The colour of a section's name and count, such as "Columns (5)", on a background.</summary>
    /// <param name="background">The background the name is drawn on (see <see cref="Base"/>).</param>
    public static Color SectionName(Color background) => ColorContrast.Pick(SectionNameBright, SectionNameDark, background);

    /// <summary>The colour of the header row of a section's table, on a background.</summary>
    /// <param name="background">The background the header is drawn on (see <see cref="Base"/>).</param>
    public static Color TableHeader(Color background) => AppLook.ColumnHeader(background);
}
