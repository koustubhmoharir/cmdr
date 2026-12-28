using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// Shared appearance of a striped list row and of the current row. The current row has a faint blue band across it, bold text and a yellow arrow in
/// the gutter, which is solid while the list has the focus. A name on a block of its own colour is not the current row: it is a pinned item, or, with
/// the block dimmed, a marked one.
/// </summary>
public static class ListRowStyle
{
    // How far the band of the current row is from the background toward the blue accent, in percent.
    private const int CursorPercent = 30;
    private static readonly Color FallbackCursorBand = new(0x25, 0x3D, 0x50);
    private static readonly Color ArrowBright = new(0xFF, 0xD7, 0x5F);
    private static readonly Color ArrowDark = new(0x8A, 0x5A, 0x00);

    /// <summary>The background of a row that is not the current one: every second row is striped.</summary>
    public static Color Band(int row, Color background, Color stripe) => row % 2 == 1 ? stripe : background;

    /// <summary>
    /// The background of the current row: the background mixed with a little blue, so that it is apart from the grey of the stripes on a dark
    /// terminal and on a light one. The background is found as <see cref="RowStripe.For"/> finds it.
    /// </summary>
    /// <param name="normal">The view's normal attribute.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, when it reported one.</param>
    public static Color CursorBand(Attribute normal, Attribute? terminalDefaults)
    {
        Color background = terminalDefaults is { Background.A: not 0 } defaults ? defaults.Background : normal.Background;
        if (background.A == 0) return FallbackCursorBand;
        static int Mix(int from, int to) => from + (to - from) * CursorPercent / 100;
        Color accent = PickerColors.Repo;
        return new Color(Mix(background.R, accent.R), Mix(background.G, accent.G), Mix(background.B, accent.B));
    }

    /// <summary>The weight of a row's text.</summary>
    public static TextStyle Weight(bool isCursor) => isCursor ? TextStyle.Bold : TextStyle.None;

    /// <summary>The gutter's text: the arrow of the current row, solid while the list has the focus.</summary>
    public static string Gutter(bool isCursor, bool focused) => !isCursor ? " " : focused ? "►" : ">";

    /// <summary>The look of the gutter's arrow on the band of the current row.</summary>
    public static Attribute Arrow(Color band) => new(ColorContrast.Pick(ArrowBright, ArrowDark, band), band, TextStyle.Bold);

    /// <summary>The look of a name: a pinned one on its own colour, a marked one on its own colour dimmed, any other on the band of its row.</summary>
    public static Attribute Name(bool pinned, bool marked, Color band, TextStyle rowStyle, Color name) => pinned || marked
        ? SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: !pinned)
        : new Attribute(name, band, rowStyle);
}
