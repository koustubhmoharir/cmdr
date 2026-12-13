using Terminal.Gui.Drawing;

namespace Shared.Tui.Files;

/// <summary>
/// The text of the permissions of an entry in the two <see cref="ModeFormat"/>s, and its coloured parts. The permissions are the ten characters ls
/// shows (see <see cref="Shared.Core.FileDetails"/>): the type letter, then three groups of read, write and execute. Text of another length is
/// shown as it is, with no colours.
/// </summary>
public static class ModeText
{
    private const int Length = 10;

    /// <summary>The text of the permissions in a format. It is the texts of <see cref="Parts"/> together.</summary>
    /// <param name="permissions">The permissions, as ls shows them. Empty when unknown.</param>
    /// <param name="format">The format.</param>
    public static string Text(string permissions, ModeFormat format) =>
        string.Concat(Parts(permissions, format).Select(part => part.Text));

    /// <summary>
    /// The text of the permissions in a format, in parts that have their colours: each letter or digit of a group has the colour of the group (see
    /// <see cref="ModeColors.ForGroup"/>), and a special bit has <see cref="ModeColors.Special"/>. The type letter and the blanks have the normal colour.
    /// </summary>
    /// <param name="permissions">The permissions, as ls shows them. Empty when unknown.</param>
    /// <param name="format">The format.</param>
    /// <param name="isFolder">Whether the entry is a folder, whose usual group is rwx. A file's is rw-.</param>
    /// <param name="usual">The colour of a usual group: the entry's name's, so that a group that stands out is an unusual one. Null colours it as any other.</param>
    public static IReadOnlyList<FileListPart> Parts(string permissions, ModeFormat format, bool isFolder = false, Color? usual = null)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (permissions.Length == 0)
        {
            return [];
        }

        if (permissions.Length != Length)
        {
            return [new FileListPart(permissions, null)];
        }

        Color ColourAt(int start)
        {
            (bool read, bool write, bool execute) = Bits(permissions, start);
            return usual is { } colour && read && write && execute == isFolder ? colour : ModeColors.ForGroup(read, write, execute);
        }

        return format == ModeFormat.Numeric ? NumericParts(permissions, ColourAt) : SpacedParts(permissions, ColourAt);
    }

    // "- rw- r-- r--": the type letter, then each group after a blank, one part per character.
    private static List<FileListPart> SpacedParts(string permissions, Func<int, Color> colourAt)
    {
        var parts = new List<FileListPart> { new(permissions[..1], null) };
        for (int group = 0; group < 3; group++)
        {
            int start = 1 + (group * 3);
            parts.Add(new FileListPart(" ", null));
            Color groupColour = colourAt(start);
            for (int i = start; i < start + 3; i++)
            {
                parts.Add(new FileListPart(permissions[i].ToString(), IsSpecial(permissions[i]) ? ModeColors.Special : groupColour));
            }
        }

        return parts;
    }

    // "4755": the special bits as a leading digit when any is set, then the digit of each group, in the group's colour.
    private static List<FileListPart> NumericParts(string permissions, Func<int, Color> colourAt)
    {
        var parts = new List<FileListPart>(4);
        int special = SpecialDigit(permissions);
        if (special > 0)
        {
            parts.Add(new FileListPart(special.ToString(), ModeColors.Special));
        }

        for (int group = 0; group < 3; group++)
        {
            int start = 1 + (group * 3);
            parts.Add(new FileListPart(Digit(permissions, start).ToString(), colourAt(start)));
        }

        return parts;
    }

    // The digit of the special bits: setuid 4 (s or S in the first group), setgid 2 (in the second) and sticky 1 (t or T in the third).
    private static int SpecialDigit(string permissions) =>
        (IsSpecial(permissions[3]) ? 4 : 0) + (IsSpecial(permissions[6]) ? 2 : 0) + (IsSpecial(permissions[9]) ? 1 : 0);

    // The octal digit of a group: read 4, write 2, execute 1. A special letter counts as the execute bit it stands on.
    private static int Digit(string permissions, int start)
    {
        (bool read, bool write, bool execute) = Bits(permissions, start);
        return (read ? 4 : 0) + (write ? 2 : 0) + (execute ? 1 : 0);
    }

    private static (bool Read, bool Write, bool Execute) Bits(string permissions, int start) =>
        (permissions[start] == 'r', permissions[start + 1] == 'w', IsExecute(permissions[start + 2]));

    // The execute bit: x, and s or t, which are x with a special bit set. A capital S or T has no execute bit.
    private static bool IsExecute(char letter) => letter is 'x' or 's' or 't';

    private static bool IsSpecial(char letter) => letter is 's' or 'S' or 't' or 'T';
}
