using Cmdr.Core.Session;
using Shared.Tui;
using Terminal.Gui.Drawing;

namespace Cmdr.Tui;

/// <summary>
/// Colors of the status glyphs. A coloured status has a bright variant, which reads on dark backgrounds, and a dark variant,
/// which reads on light ones. <see cref="For"/> picks whichever contrasts more with the background of the row.
/// </summary>
internal static class StatusColors
{
    private static readonly Color BrightWarning = new(0xE5, 0xA5, 0x0A);
    private static readonly Color DarkGreen = new(0x10, 0x7C, 0x10);
    private static readonly Color DarkOlive = new(0x6B, 0x60, 0x00);
    private static readonly Color DarkRed = new(0xC5, 0x0F, 0x1F);
    private static readonly Color DarkAmber = new(0x8A, 0x5A, 0x00);
    private static readonly Color DarkCyan = new(0x0F, 0x6B, 0x73);

    /// <summary>
    /// The glyph color for <paramref name="kind"/> on <paramref name="background"/>. Kinds without a color keep
    /// <paramref name="normalForeground"/>. When the background is the terminal default (<see cref="Color.None"/>, or an
    /// unset color) the contrast cannot be computed, so the bright variant is used. Otherwise the variant with the higher
    /// <see cref="ColorContrast.ContrastRatio"/> wins, and a tie goes to the bright variant.
    /// </summary>
    public static Color For(StatusKind kind, Color background, Color normalForeground)
    {
        if (!TryGetVariants(kind, out Color bright, out Color dark))
        {
            return normalForeground;
        }

        return ColorContrast.Pick(bright, dark, background);
    }

    /// <summary>The bright and dark variants of a kind, or false when the kind has no color.</summary>
    private static bool TryGetVariants(StatusKind kind, out Color bright, out Color dark)
    {
        switch (kind)
        {
            case StatusKind.Ready:
            case StatusKind.Success:
                bright = new Color(ColorName16.BrightGreen);
                dark = DarkGreen;
                return true;

            case StatusKind.Running:
            case StatusKind.Starting:
                bright = new Color(ColorName16.BrightYellow);
                dark = DarkOlive;
                return true;

            case StatusKind.Stopping:
            case StatusKind.Failure:
                bright = new Color(ColorName16.BrightRed);
                dark = DarkRed;
                return true;

            case StatusKind.Warning:
                bright = BrightWarning;
                dark = DarkAmber;
                return true;

            case StatusKind.Queued:
                bright = new Color(ColorName16.BrightCyan);
                dark = DarkCyan;
                return true;

            default:
                bright = default;
                dark = default;
                return false;
        }
    }
}
