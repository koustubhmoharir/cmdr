using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Grid;

/// <summary>
/// The background of the cursor's row in the result grid: the row's base background, a little of the way toward the cursor cell's background,
/// so that the whole line reads as the cursor's line. Pure: no views or drivers involved, the terminal's defaults are passed in.
/// </summary>
/// <remarks>
/// <para>
/// The shade is <see cref="Percent"/> of the way from the base background toward <see cref="Background"/>, the background of the cursor cell,
/// computed in integer arithmetic as <see cref="Shared.Tui.RowStripe"/> computes its shade.
/// </para>
/// <para>
/// The base is, in order: the terminal's default background when the terminal reported its default colors (the driver's
/// <c>DefaultAttribute</c>, when both its colors are explicit); otherwise the view's normal background, when the normal colors are explicit;
/// otherwise <see cref="FallbackBase"/>. The normal colors are the default (alpha 0) when the view uses the terminal's own colors, which is why
/// the terminal's defaults are preferred.
/// </para>
/// </remarks>
public static class CursorRow
{
    /// <summary>How far the row's background is from its base toward the cursor's background, in percent.</summary>
    public const int Percent = 50;

    /// <summary>The background of the cursor cell, which the row's background is blended toward.</summary>
    public static readonly Color Background = new(0x26, 0x4F, 0x78);

    /// <summary>The base used when neither the terminal's defaults nor explicit normal colors are known.</summary>
    public static readonly Color FallbackBase = new(0x1E, 0x1E, 0x1E);

    /// <summary>
    /// The background of the cursor's row for a view whose normal attribute is <paramref name="normal"/>, given the terminal's default
    /// attribute, or <c>null</c> when it is not known.
    /// </summary>
    /// <param name="normal">The view's normal attribute.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, when it reported one.</param>
    /// <returns>The background of the cursor's row.</returns>
    public static Color For(Attribute normal, Attribute? terminalDefaults)
    {
        if (terminalDefaults is { } defaults && IsExplicit(defaults))
        {
            return Blend(defaults.Background);
        }

        if (IsExplicit(normal))
        {
            return Blend(normal.Background);
        }

        return Blend(FallbackBase);
    }

    private static bool IsExplicit(Attribute attr) => attr.Foreground.A != 0 && attr.Background.A != 0;

    private static Color Blend(Color from) => new(
        Mix(from.R, Background.R),
        Mix(from.G, Background.G),
        Mix(from.B, Background.B));

    /// <summary>The channel <see cref="Percent"/> of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static int Mix(int from, int to) => from + (to - from) * Percent / 100;
}
