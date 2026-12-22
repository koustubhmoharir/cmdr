using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Scratchpad.Tui;

/// <summary>
/// The look of a drawn cell of a block: the content as mdedit styles it, the border dim and in the accent colour where it shows
/// the cursor, the current item or grid cell on its own colour as a list's current row, and selected text reversed. Pure.
/// </summary>
internal static class PadColors
{
    /// <summary>The attribute of a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="normal">The view's normal attribute.</param>
    /// <param name="background">The background that the terminal shows where the normal attribute has none.</param>
    /// <param name="caret">Whether the cursor is inside a text, where the item or cell is not highlighted.</param>
    /// <param name="terminal">The terminal's colours, for a highlight of text in the default colour.</param>
    /// <param name="focused">Whether the view has the focus.</param>
    public static Attribute For(PadCell cell, Attribute normal, Color background, bool caret, Attribute? terminal, bool focused)
    {
        Attribute attribute = cell.Kind switch
        {
            PadCellKind.Border => MdColors.For(new(Mdedit.Core.Render.StyleRole.TableBorder), normal),
            PadCellKind.CursorBorder => new Attribute(MdColors.Accent, normal.Background, TextStyle.Bold),
            PadCellKind.Caption => new Attribute(normal.Foreground, normal.Background, TextStyle.Bold),
            _ => MdColors.For(cell.Style, normal),
        };

        // The theme's colours are chosen for dark terminals: on a light one the darker shade of them is read better.
        if (attribute.Background == normal.Background && attribute.Foreground != normal.Foreground)
        {
            attribute = new Attribute(Readable(attribute.Foreground, background), attribute.Background,
                attribute.Style & (background.A != 0 && IsLight(background) ? ~TextStyle.Faint : ~TextStyle.None));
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

        if (!caret && (cell.Flags & (PadCellFlags.Current | PadCellFlags.Selected)) != 0)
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

    private static bool IsLight(Color background) =>
        ColorContrast.ContrastRatio(new Color(0, 0, 0), background) > ColorContrast.ContrastRatio(new Color(0xFF, 0xFF, 0xFF), background);
}
