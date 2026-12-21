using Terminal.Gui.Input;

namespace Shared.Tui;

/// <summary>Vertical scrolling for lists whose selection can move off screen.</summary>
public static class ListScroll
{
    /// <summary>The signed number of rows to scroll for a wheel event, or zero for other input.</summary>
    public static int WheelDelta(MouseFlags flags) =>
        flags.HasFlag(MouseFlags.WheeledDown) ? 3 : flags.HasFlag(MouseFlags.WheeledUp) ? -3 : 0;

    /// <summary>Keep the last page full when scrolling or when the list shrinks.</summary>
    public static int ClampOffset(int offset, int count, int height) =>
        Math.Clamp(offset, 0, Math.Max(0, count - Math.Max(1, height)));
}
