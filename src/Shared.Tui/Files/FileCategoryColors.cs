using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Files;

/// <summary>
/// The colours of the extensions of the file names in a file list, one for each <see cref="FileCategory"/>. An extension is drawn in the colour of its
/// category, so that the kinds of file stand out in a list. Each colour is a bright one on a dark background and a dark one on a light background (see
/// <see cref="ColorContrast.Pick"/>). Red is left for errors and orange for the characters a search matched.
/// </summary>
public static class FileCategoryColors
{
    /// <summary>
    /// The colour of an extension of a category, on the background the name is drawn on. Null for <see cref="FileCategory.Other"/>, which the caller draws
    /// in the file name's colour (see <see cref="PickerColors.Name"/>).
    /// </summary>
    /// <param name="category">The category of the extension.</param>
    /// <param name="background">The background the name is drawn on.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, used when <paramref name="background"/> is transparent.</param>
    public static Color? Of(FileCategory category, Color background, Attribute? terminalDefaults = null)
    {
        if (Pair(category) is not { } pair)
        {
            return null;
        }

        return ColorContrast.Pick(pair.Bright, pair.Dark, PickerColors.Resolve(background, terminalDefaults));
    }

    // The bright and dark colours of each category. A category without a pair is Other.
    private static (Color Bright, Color Dark)? Pair(FileCategory category) => category switch
    {
        FileCategory.Script => (new Color(0x5F, 0xD7, 0x5F), new Color(0x1A, 0x7F, 0x1A)),
        FileCategory.Code => (new Color(0x61, 0xAF, 0xEF), new Color(0x0B, 0x5C, 0xAD)),
        FileCategory.Project => (new Color(0xE8, 0x79, 0xF9), new Color(0x9B, 0x1F, 0xB0)),
        FileCategory.Text => (new Color(0xF0, 0xF0, 0xF0), new Color(0x20, 0x20, 0x20)),
        FileCategory.Document => (new Color(0xF0, 0x8C, 0xC0), new Color(0xA8, 0x24, 0x6E)),
        FileCategory.Data => (new Color(0x3F, 0xD0, 0xC9), new Color(0x00, 0x70, 0x6C)),
        FileCategory.Media => (new Color(0xB7, 0x94, 0xF6), new Color(0x6B, 0x3F, 0xC0)),
        FileCategory.Archive => (new Color(0xC9, 0x8F, 0x62), new Color(0x84, 0x50, 0x1F)),
        FileCategory.Generated => (new Color(0x8A, 0x8F, 0x98), new Color(0x66, 0x6B, 0x73)),
        _ => null,
    };
}
