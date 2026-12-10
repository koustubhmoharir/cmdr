using Shared.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cmdr.Tui;

/// <summary>
/// Colors of the command list's names and details: group names, exclusive group names, command names, the start time, the durations,
/// and the dimmed look of an item that cannot start now. The named colors have a bright and a dark variant, and
/// <see cref="ColorContrast.Pick"/> chooses whichever contrasts more with the background of the row, as for the status glyphs.
/// </summary>
internal static class ListColors
{
    private static readonly Color BrightGroupName = new(0x5C, 0x9C, 0xF5);
    private static readonly Color DarkGroupName = new(0x1F, 0x5F, 0xAF);
    private static readonly Color BrightExclusiveGroupName = new(0xD6, 0x70, 0xD6);
    private static readonly Color DarkExclusiveGroupName = new(0x8B, 0x2D, 0x8B);
    private static readonly Color BrightCommandName = new(0xE8, 0xD8, 0xB0);
    private static readonly Color DarkCommandName = new(0x6B, 0x5A, 0x2E);
    private static readonly Color BrightTime = new(0x8F, 0xA3, 0xB8);
    private static readonly Color DarkTime = new(0x4F, 0x62, 0x75);
    private static readonly Color BrightDuration = new(0xB9, 0xA6, 0xE8);
    private static readonly Color DarkDuration = new(0x5E, 0x4B, 0x9C);

    /// <summary>The name of a group header, on <paramref name="background"/>. Parallel and sequential groups use it.</summary>
    public static Color GroupName(Color background) => ColorContrast.Pick(BrightGroupName, DarkGroupName, background);

    /// <summary>The name of an exclusive group's header, on <paramref name="background"/>.</summary>
    public static Color ExclusiveGroupName(Color background) =>
        ColorContrast.Pick(BrightExclusiveGroupName, DarkExclusiveGroupName, background);

    /// <summary>The name of a command, on <paramref name="background"/>.</summary>
    public static Color CommandName(Color background) => ColorContrast.Pick(BrightCommandName, DarkCommandName, background);

    /// <summary>The start time in the detail line of a command, on <paramref name="background"/>.</summary>
    public static Color Time(Color background) => ColorContrast.Pick(BrightTime, DarkTime, background);

    /// <summary>The durations in the detail line of a command, on <paramref name="background"/>.</summary>
    public static Color Duration(Color background) => ColorContrast.Pick(BrightDuration, DarkDuration, background);

    /// <summary>
    /// The look of an item that cannot start now: its foreground mixed halfway with the background, per channel and rounded, and its
    /// style unchanged. When the background is the terminal default (<see cref="Color.None"/>, or an unset color) the mix cannot be
    /// computed, so the style gets <see cref="TextStyle.Faint"/> instead and the foreground is kept.
    /// </summary>
    public static Attribute Dim(Attribute attr)
    {
        Color background = attr.Background;
        if (background.A == 0)
        {
            return new Attribute(attr.Foreground, attr.Background, attr.Style | TextStyle.Faint);
        }

        Color foreground = attr.Foreground;
        var mixed = new Color(
            Mix(foreground.R, background.R),
            Mix(foreground.G, background.G),
            Mix(foreground.B, background.B));
        return new Attribute(mixed, attr.Background, attr.Style);
    }

    /// <summary>The average of two channels, rounded half away from zero.</summary>
    private static int Mix(int foreground, int background) =>
        (int)Math.Round((foreground + background) / 2.0, MidpointRounding.AwayFromZero);
}
