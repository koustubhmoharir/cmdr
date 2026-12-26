using Mdedit.Core.Editing;
using Shared.Tui;
using Terminal.Gui.Drawing;

namespace Mdedit.Tui;

internal static class AsciidocPalette
{
    /// <summary>
    /// The colour combinations of <see cref="AsciidocColors"/>. Each has its own background, so that it is read the same on a dark and a light
    /// terminal, with a contrast of at least 4.5.
    /// </summary>
    private static readonly Dictionary<string, (Color Text, Color Background)> Combinations = new()
    {
        ["red"] = (new(0xFF, 0xFF, 0xFF), new(0xB3, 0x26, 0x1E)),
        ["orange"] = (new(0x1E, 0x1E, 0x1E), new(0xE8, 0x91, 0x3A)),
        ["yellow"] = (new(0x1E, 0x1E, 0x1E), new(0xF2, 0xD6, 0x4B)),
        ["green"] = (new(0xFF, 0xFF, 0xFF), new(0x2E, 0x7D, 0x32)),
        ["teal"] = (new(0xFF, 0xFF, 0xFF), new(0x00, 0x79, 0x7F)),
        ["blue"] = (new(0xFF, 0xFF, 0xFF), new(0x1F, 0x5F, 0xBF)),
        ["purple"] = (new(0xFF, 0xFF, 0xFF), new(0x7B, 0x3F, 0xA0)),
        ["gray"] = (new(0xFF, 0xFF, 0xFF), new(0x5F, 0x66, 0x72)),
    };

    /// <summary>The text and background of a named combination.</summary>
    public static (Color Text, Color Background) Combination(string name) => Combinations[name];

    internal static IReadOnlyList<PaletteCommand> Commands(Action<string?> choose) =>
    [
        .. AsciidocColors.Names.Select(name =>
            new PaletteCommand(char.ToUpperInvariant(name[0]) + name[1..], () => choose(name))
            {
                Preview = Combination(name),
            }),
        new PaletteCommand("No color", () => choose(null)),
    ];
}
