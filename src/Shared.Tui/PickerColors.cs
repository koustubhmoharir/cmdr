using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The fixed colours of the file lists and of the file pickers: the Open file dialog, and termex's recent files popup. The coloured parts of a row
/// are these; the rest of the row uses the normal foreground. They are fixed RGB values rather than the theme's roles, so the rows read the same
/// on a dark terminal and on a light one.
/// </summary>
public static class PickerColors
{
    private static readonly Color NameBright = new(0xD6, 0xCC, 0x94);
    private static readonly Color NameDark = new(0x6B, 0x5E, 0x12);
    private static readonly Color FolderNameBright = new(0xA6, 0xCF, 0xA4);
    private static readonly Color FolderNameDark = new(0x2B, 0x66, 0x33);
    private static readonly Color MatchBright = new(0xFF, 0x9F, 0x43);
    private static readonly Color MatchDark = new(0xB8, 0x50, 0x00);
    private static readonly Color CountBright = new(0xC6, 0xA0, 0xE8);
    private static readonly Color CountDark = new(0x7A, 0x3F, 0xA8);

    /// <summary>
    /// The directory. A muted grey (between the two backgrounds' extremes) that stays behind the file name on both kinds of terminal.
    /// </summary>
    public static readonly Color Directory = new(0x8A, 0x8F, 0x98);

    /// <summary>
    /// The blue accent: the name of the outermost repository folder in the directory of a recent file, in the recent files popup. It is clearly
    /// apart from the grey directory, and from the names (see <see cref="Name"/>).
    /// </summary>
    public static readonly Color Repo = new(0x61, 0xAF, 0xEF);

    /// <summary>
    /// The label of a header of a find, such as <c>Recent in </c> or <c>Found in </c>, drawn bold. It is the level two heading colour of mdedit, a fixed
    /// value like the others, so the labels read the same on a dark terminal and on a light one.
    /// </summary>
    public static readonly Color Section = new(0x61, 0xAF, 0xEF);

    /// <summary>
    /// The <c>(not found)</c> column: the same muted red as logvu's and cfgedit's errors (xterm 167).
    /// </summary>
    public static readonly Color Missing = new(0xD7, 0x5F, 0x5F);

    /// <summary>
    /// The colour of a file name in the file lists and the recent files: pale yellow, or a dark yellow when the background is light (see
    /// <see cref="ColorContrast.Pick"/>). A transparent background is the terminal's, so the terminal's defaults decide it when they are given.
    /// </summary>
    /// <param name="background">The background the name is drawn on.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, used when <paramref name="background"/> is transparent.</param>
    public static Color Name(Color background, Attribute? terminalDefaults = null) =>
        ColorContrast.Pick(NameBright, NameDark, Resolve(background, terminalDefaults));

    /// <summary>The colour of a folder name in the file lists: pale green, or a dark green when the background is light, as <see cref="Name"/>.</summary>
    /// <param name="background">The background the name is drawn on.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, used when <paramref name="background"/> is transparent.</param>
    public static Color FolderName(Color background, Attribute? terminalDefaults = null) =>
        ColorContrast.Pick(FolderNameBright, FolderNameDark, Resolve(background, terminalDefaults));

    /// <summary>The colour of the characters a find matched in a name: an orange that stands out from <see cref="Name"/> and <see cref="FolderName"/>, as they do.</summary>
    /// <param name="background">The background the name is drawn on.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, used when <paramref name="background"/> is transparent.</param>
    public static Color Match(Color background, Attribute? terminalDefaults = null) =>
        ColorContrast.Pick(MatchBright, MatchDark, Resolve(background, terminalDefaults));

    /// <summary>The colour of the item counts of an archive, such as <c>214 items</c>: a violet that stands out from the names, as they do.</summary>
    /// <param name="background">The background the count is drawn on.</param>
    /// <param name="terminalDefaults">The terminal's default attribute, used when <paramref name="background"/> is transparent.</param>
    public static Color Count(Color background, Attribute? terminalDefaults = null) =>
        ColorContrast.Pick(CountBright, CountDark, Resolve(background, terminalDefaults));

    // The background a colour is picked on: the terminal's own when the background is transparent. Internal so that the extension colours (see
    // FileCategoryColors) pick by the same background as the names.
    internal static Color Resolve(Color background, Attribute? terminalDefaults) =>
        background.A != 0 ? background : terminalDefaults?.Background ?? background;
}
