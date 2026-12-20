using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The colors of a selected item whose name is drawn on its own color, as the focused row of a list draws it.
/// </summary>
public static class SelectionColors
{
    private static readonly Color Black = new(0x00, 0x00, 0x00);
    private static readonly Color White = new(0xFF, 0xFF, 0xFF);
    private static readonly Color LightGray = new(0xC0, 0xC0, 0xC0);

    /// <summary>Resolve terminal-default text before using its foreground as a selection background.</summary>
    public static Attribute OnOwnColor(Attribute text, Attribute? terminalDefaults, bool dimmed)
    {
        Color foreground = text.Foreground;
        if (foreground.A == 0)
        {
            Color background = text.Background.A != 0 ? text.Background : terminalDefaults?.Background ?? Color.None;
            foreground = terminalDefaults is { } defaults && defaults.Foreground.A != 0
                ? defaults.Foreground
                : ColorContrast.Pick(White, Black, background);
        }
        return OnOwnColor(foreground, text.Style, dimmed);
    }

    /// <summary>
    /// The look of the selected item's name: its own <paramref name="color"/> as the background, and black or white as the foreground,
    /// whichever <see cref="ColorContrast.ContrastRatio"/> makes more legible (a tie goes to black). When <paramref name="dimmed"/>, the
    /// background is <paramref name="color"/> mixed halfway with black, and white is replaced by light gray, so the name reads as
    /// dimmed. The style is <paramref name="style"/>, without <see cref="TextStyle.Faint"/>.
    /// </summary>
    public static Attribute OnOwnColor(Color color, TextStyle style, bool dimmed)
    {
        Color background = dimmed
            ? new Color(Mix(color.R, 0), Mix(color.G, 0), Mix(color.B, 0))
            : color;
        Color foreground = ColorContrast.ContrastRatio(White, background) > ColorContrast.ContrastRatio(Black, background)
            ? (dimmed ? LightGray : White)
            : Black;
        return new Attribute(foreground, background, style);
    }

    /// <summary>The average of two channels, rounded half away from zero.</summary>
    private static int Mix(int foreground, int background) =>
        (int)Math.Round((foreground + background) / 2.0, MidpointRounding.AwayFromZero);
}
