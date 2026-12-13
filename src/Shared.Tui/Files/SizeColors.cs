using Terminal.Gui.Drawing;

namespace Shared.Tui.Files;

/// <summary>
/// The colours of the sizes in the Size column. The whole number with its unit has one colour, by the size's magnitude (see
/// <see cref="ByteSize.Magnitude"/>), so a large file catches the eye. The steps differ clearly from one another and are legible on a dark
/// background and on the row stripe.
/// </summary>
public static class SizeColors
{
    private static readonly Color Bytes = new(0x8A, 0x8F, 0x98);
    private static readonly Color Kilobytes = new(0x7F, 0xC8, 0xD8);
    private static readonly Color Megabytes = new(0xB9, 0xA5, 0xF0);
    private static readonly Color Gigabytes = new(0xFF, 0x7F, 0xB0);

    /// <summary>The colour of a size: dim grey for bytes, then cyan, violet and pink for KB, MB and GB. A terabyte or more is GB.</summary>
    /// <param name="bytes">The size in bytes. Not negative.</param>
    public static Color Of(long bytes) => ByteSize.Magnitude(bytes) switch
    {
        SizeFormat.Bytes => Bytes,
        SizeFormat.Kilobytes => Kilobytes,
        SizeFormat.Megabytes => Megabytes,
        _ => Gigabytes,
    };
}
