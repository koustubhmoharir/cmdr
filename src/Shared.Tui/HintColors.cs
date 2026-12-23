using Terminal.Gui.Drawing;

namespace Shared.Tui;

/// <summary>Colours for the clickable buttons in <see cref="HintsLine"/>.</summary>
public readonly record struct HintColors(Color Background, Color Key, Color Text)
{
    /// <summary>Buttons on dark or unknown backgrounds.</summary>
    public static readonly HintColors Dark = new(
        new Color(0x34, 0x3C, 0x49), new Color(0xE0, 0xBE, 0x7E), new Color(0xD8, 0xDE, 0xE9));

    /// <summary>Buttons on light backgrounds.</summary>
    public static readonly HintColors Light = new(
        new Color(0xDE, 0xE4, 0xED), new Color(0x80, 0x50, 0x0B), new Color(0x37, 0x41, 0x51));

    internal static HintColors For(Color background)
    {
        var white = new Color(255, 255, 255);
        return ColorContrast.Pick(white, new Color(0, 0, 0), background).Equals(white) ? Dark : Light;
    }
}
