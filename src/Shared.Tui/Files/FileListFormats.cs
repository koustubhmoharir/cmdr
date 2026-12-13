namespace Shared.Tui.Files;

/// <summary>How the Size column shows a size: Automatic picks the unit, the others show the number in one fixed unit.</summary>
public enum SizeFormat
{
    /// <summary>The unit that keeps the number under 1,024, with its unit after it (see <see cref="ByteSize.Format"/>).</summary>
    Automatic,

    /// <summary>Whole bytes.</summary>
    Bytes,

    /// <summary>Kilobytes (1,024 bytes), with one decimal.</summary>
    Kilobytes,

    /// <summary>Megabytes (1,024 kilobytes), with two decimals.</summary>
    Megabytes,

    /// <summary>Gigabytes (1,024 megabytes), with two decimals.</summary>
    Gigabytes,
}

/// <summary>How the Mode column shows the permissions of an entry.</summary>
public enum ModeFormat
{
    /// <summary>The ten characters as ls shows them, with a blank after the type letter and between the groups: "- rw- r-- r--".</summary>
    Text,

    /// <summary>The octal digits of the three groups, with a leading digit when a special bit is set: "644" or "4755".</summary>
    Numeric,
}

/// <summary>The formats of the standard columns of a file list. The defaults are the ones the columns have without a choice.</summary>
/// <param name="Size">The format of the Size column.</param>
/// <param name="Modified">
/// The .NET format string of the Modified column (see <see cref="ModifiedText"/>), or null for Automatic.
/// </param>
/// <param name="Mode">The format of the Mode column.</param>
public sealed record FileListFormats(
    SizeFormat Size = SizeFormat.Automatic,
    string? Modified = null,
    ModeFormat Mode = ModeFormat.Text)
{
    /// <summary>The formats the columns use when none is given.</summary>
    public static FileListFormats Default { get; } = new();
}
