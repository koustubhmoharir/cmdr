namespace Scratchpad.Core;

/// <summary>The limits of the scratchpad format.</summary>
public static class PadLimits
{
    /// <summary>The largest column or row of a block's corner; the smallest is its negative.</summary>
    public const int MaxCoordinate = 1_000_000;

    /// <summary>The smallest given width or height of a block.</summary>
    public const int MinSize = 3;

    /// <summary>The largest width or height of a block, and the largest width of a grid column.</summary>
    public const int MaxSize = 10_000;

    /// <summary>
    /// The widest that Shift+Enter on a right edge fits a block to its content. Wider content wraps in a block of this width, so a
    /// fitted block stays within a terminal's columns.
    /// </summary>
    public const int MaxFitWidth = 120;

    /// <summary>The tallest that Shift+Enter on a bottom edge fits a block to its content, so a fitted block stays within a screen.</summary>
    public const int MaxFitHeight = 40;

    /// <summary>The most columns of a grid, which is what the AsciiDoc viewer reads.</summary>
    public const int MaxColumns = 1000;

    /// <summary>The largest scratchpad that is read, in bytes of UTF-8.</summary>
    public const int MaxBytes = 1 << 20;
}
