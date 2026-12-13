using Terminal.Gui.Drawing;

namespace Shared.Tui.Files;

/// <summary>
/// The colours of the permissions in a file list. A group of three letters has the colour of its read, write and execute combination, the same in
/// every position, so that a group reads at a glance. A special bit (setuid, setgid or sticky) has a colour of its own. Every colour is legible on
/// a dark background and on the row stripe.
/// </summary>
public static class ModeColors
{
    /// <summary>The colour of a special bit, set apart from the groups.</summary>
    public static readonly Color Special = new(0xE6, 0x6E, 0xE6);

    private static readonly Color Nothing = new(0x80, 0x80, 0x80);
    private static readonly Color Yellow = new(0xE5, 0xC0, 0x4D);
    private static readonly Color LightGreen = new(0x9C, 0xD8, 0x6B);
    private static readonly Color DeepGreen = new(0x2E, 0xA0, 0x5A);
    private static readonly Color PaleRed = new(0xFF, 0xA0, 0xA0);
    private static readonly Color Red = new(0xE0, 0x5A, 0x5A);
    private static readonly Color DarkRed = new(0xC0, 0x40, 0x40);

    /// <summary>The colour of a group with the given read, write and execute bits.</summary>
    /// <remarks>
    /// Read alone is the blue of the repository names, and read and write alone is yellow. Read and execute, and all three, are two greens. The rare
    /// groups without read are three shades of red. The usual group of a file or a folder takes the colour of its name instead (see
    /// <see cref="ModeText.Parts"/>).
    /// </remarks>
    public static Color ForGroup(bool read, bool write, bool execute) => (read, write, execute) switch
    {
        (false, false, false) => Nothing,
        (true, false, false) => PickerColors.Repo,
        (true, true, false) => Yellow,
        (true, false, true) => LightGreen,
        (true, true, true) => DeepGreen,
        (false, true, false) => PaleRed,
        (false, true, true) => Red,
        _ => DarkRed,
    };
}
