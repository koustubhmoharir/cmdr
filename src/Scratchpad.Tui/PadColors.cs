using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Scratchpad.Tui;

/// <summary>
/// The look of a drawn cell of a block: the content as mdedit styles it, lines dim, in a soft shade of
/// the accent colour on the cursor's block and in the accent colour at the cursor itself, green around several selected cells, a character under a notch reversed in that colour, the bullet of the current item and selected items
/// on their own colour as a list's current row, and selected text reversed. Pure.
/// </summary>
internal static class PadColors
{
    /// <summary>The green of the lines around several selected cells of a grid, apart from the accent colour around the current one.</summary>
    public static readonly Color SelectionLine = new(0x98, 0xC3, 0x79);

    /// <summary>
    /// The colour combinations of <see cref="PadTextColors"/>. Each has its own background, so that it is read the same on a dark and a light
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

    /// <summary>The attribute of a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="normal">The view's normal attribute.</param>
    /// <param name="background">The background that the terminal shows where the normal attribute has none.</param>
    /// <param name="terminal">The terminal's colours, for a highlight of text in the default colour.</param>
    /// <param name="focused">Whether the view has the focus.</param>
    public static Attribute For(PadCell cell, Attribute normal, Color background, Attribute? terminal, bool focused)
    {
        // A notch on a character is the accent colour reversed, whatever the character is.
        bool notch = (cell.Flags & PadCellFlags.Notch) != 0;
        Attribute attribute = notch ? new Attribute(MdColors.Accent, normal.Background, TextStyle.Bold | TextStyle.Reverse) : cell.Kind switch
        {
            PadCellKind.Border => MdColors.For(new(Mdedit.Core.Render.StyleRole.TableBorder), normal),
            PadCellKind.CursorBorder => new Attribute(MdColors.Accent, normal.Background),
            PadCellKind.CursorLine => new Attribute(MdColors.Accent, normal.Background, TextStyle.Bold),
            PadCellKind.SelectionLine => new Attribute(SelectionLine, normal.Background, TextStyle.Bold),
            PadCellKind.Caption => new Attribute(normal.Foreground, normal.Background, TextStyle.Bold),
            _ => MdColors.For(cell.Style, normal),
        };

        if (cell.Color is { } name && !notch)
        {
            (Color text, Color fill) = Combination(name);
            attribute = new Attribute(text, fill, attribute.Style & ~TextStyle.Faint);
        }

        // The theme's colours are chosen for dark terminals: on a light one the darker shade of them is read better.
        if (attribute.Background == normal.Background && attribute.Foreground != normal.Foreground)
        {
            attribute = new Attribute(Readable(attribute.Foreground, background), attribute.Background,
                attribute.Style & (background.A != 0 && IsLight(background) ? ~TextStyle.Faint : ~TextStyle.None));
        }

        if (cell.Kind == PadCellKind.CursorBorder)
        {
            attribute = new Attribute(Softer(attribute.Foreground, background), attribute.Background, attribute.Style);
        }

        if ((cell.Flags & PadCellFlags.Header) != 0)
        {
            attribute = new Attribute(attribute.Foreground, attribute.Background, attribute.Style | TextStyle.Bold);
        }

        if (cell.Kind == PadCellKind.Source)
        {
            return (cell.Flags & PadCellFlags.Selected) != 0
                ? new Attribute(attribute.Foreground, attribute.Background, attribute.Style | TextStyle.Reverse)
                : attribute;
        }

        if ((cell.Flags & (PadCellFlags.Current | PadCellFlags.Selected)) != 0)
        {
            bool current = (cell.Flags & PadCellFlags.Current) != 0;
            var text = new Attribute(attribute.Foreground, attribute.Background, attribute.Style | TextStyle.Bold);
            return SelectionColors.OnOwnColor(text, terminal, dimmed: !(current && focused));
        }

        return attribute;
    }

    /// <summary>The colour, or a darker shade of it where that is read better on the background.</summary>
    public static Color Readable(Color colour, Color background) =>
        ColorContrast.Pick(colour, new Color(colour.R / 2, colour.G / 2, colour.B / 2), background);

    /// <summary>A shade of the colour that is nearer to the background, so that it stands out less on a dark and a light one.</summary>
    public static Color Softer(Color colour, Color background)
    {
        // Without a known background the terminal is taken for a dark one.
        Color towards = background.A == 0 ? new Color(0, 0, 0) : background;
        return new Color(Mix(colour.R, towards.R), Mix(colour.G, towards.G), Mix(colour.B, towards.B));

        static int Mix(int from, int to) => ((from * 65) + (to * 35)) / 100;
    }

    private static bool IsLight(Color background) =>
        ColorContrast.ContrastRatio(new Color(0, 0, 0), background) > ColorContrast.ContrastRatio(new Color(0xFF, 0xFF, 0xFF), background);
}
