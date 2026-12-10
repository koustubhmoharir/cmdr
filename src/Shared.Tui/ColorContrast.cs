using Terminal.Gui.Drawing;

namespace Shared.Tui;

/// <summary>
/// The contrast of colors, used to pick whichever of two colors reads better on a background.
/// </summary>
public static class ColorContrast
{
    /// <summary>
    /// Whichever of <paramref name="bright"/> and <paramref name="dark"/> contrasts more with <paramref name="background"/>. When the
    /// background is the terminal default (<see cref="Color.None"/>, or an unset color) the contrast cannot be computed, so
    /// <paramref name="bright"/> is picked. A tie goes to <paramref name="bright"/>.
    /// </summary>
    public static Color Pick(Color bright, Color dark, Color background)
    {
        if (background.A == 0)
        {
            return bright;
        }

        return ContrastRatio(dark, background) > ContrastRatio(bright, background) ? dark : bright;
    }

    /// <summary>
    /// The WCAG 2.x contrast ratio of two colors, from 1 (no contrast) to 21 (black on white). The alpha channel is ignored.
    /// </summary>
    public static double ContrastRatio(Color a, Color b)
    {
        double la = RelativeLuminance(a);
        double lb = RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>WCAG relative luminance of the sRGB channels of <paramref name="color"/>.</summary>
    private static double RelativeLuminance(Color color) =>
        0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

    private static double Linear(int channel)
    {
        double c = channel / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
