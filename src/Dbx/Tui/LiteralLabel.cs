using System.Text;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// Makes a label draw its text literally. Terminal.Gui reads a hotkey specifier (an underscore by default) in a label's text as a marker, so a
/// name, a database or a path with an underscore would lose it. Every label of dbx goes through this helper.
/// </summary>
internal static class LiteralLabel
{
    // U+FFFF is a non-character that never occurs in text: with it as the specifier, no character is marked as a hotkey.
    private static readonly Rune NoHotKey = (Rune)0xFFFF;

    /// <summary>Turns the hotkey marker off for <paramref name="label"/> and returns it. Its text is drawn as it is given.</summary>
    /// <typeparam name="T">The label's type.</typeparam>
    /// <param name="label">The label.</param>
    public static T Literal<T>(T label)
        where T : Label
    {
        label.HotKeySpecifier = NoHotKey;
        return label;
    }
}
