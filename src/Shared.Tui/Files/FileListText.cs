using System.Text;

namespace Shared.Tui.Files;

/// <summary>
/// The text of a file list as it reaches the screen. A control character in a file name (a tab, a line break, an escape) would move the
/// cursor or change the terminal, so each one is drawn as a visible substitute: the Unicode control picture for the C0 controls, and a
/// generic mark for the others.
/// </summary>
internal static class FileListText
{
    private const char Generic = '␦'; // the substitute mark for a control character that has no picture

    /// <summary>The text with control characters replaced by visible substitutes. Other characters are kept.</summary>
    public static string Printable(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.All(c => !char.IsControl(c)))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            builder.Append(char.IsControl(c) ? Substitute(c) : c);
        }

        return builder.ToString();
    }

    private static char Substitute(char c) => c switch
    {
        < ' ' => (char)(0x2400 + c), // the control pictures U+2400 to U+241F
        '\u007f' => '␡',
        _ => Generic,
    };
}
