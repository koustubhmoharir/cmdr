namespace Scratchpad.Core.Canvas;

/// <summary>A direction on the canvas, as an arrow key gives it.</summary>
public enum PadDirection
{
    /// <summary>To smaller columns.</summary>
    Left,

    /// <summary>To greater columns.</summary>
    Right,

    /// <summary>To smaller rows.</summary>
    Up,

    /// <summary>To greater rows.</summary>
    Down,
}

/// <summary>A cell of the canvas, or an offset between two of them.</summary>
/// <param name="X">The column.</param>
/// <param name="Y">The row.</param>
public readonly record struct PadPoint(int X, int Y)
{
    /// <summary>The cell next to this one in a direction.</summary>
    public PadPoint Step(PadDirection direction) => direction switch
    {
        PadDirection.Left => new PadPoint(X - 1, Y),
        PadDirection.Right => new PadPoint(X + 1, Y),
        PadDirection.Up => new PadPoint(X, Y - 1),
        _ => new PadPoint(X, Y + 1),
    };
}

/// <summary>The sides of a block that a cell of its border is on: one, or two on a corner.</summary>
[Flags]
public enum PadEdges
{
    /// <summary>The cell is not on the border.</summary>
    None = 0,

    /// <summary>The left side.</summary>
    Left = 1,

    /// <summary>The right side.</summary>
    Right = 2,

    /// <summary>The top side.</summary>
    Top = 4,

    /// <summary>The bottom side.</summary>
    Bottom = 8,
}

/// <summary>A rectangle of canvas cells.</summary>
/// <param name="X">The first column.</param>
/// <param name="Y">The first row.</param>
/// <param name="Width">The number of columns.</param>
/// <param name="Height">The number of rows.</param>
public readonly record struct PadRect(int X, int Y, int Width, int Height)
{
    /// <summary>The last column.</summary>
    public int Right => X + Width - 1;

    /// <summary>The last row.</summary>
    public int Bottom => Y + Height - 1;

    /// <summary>Whether a cell lies in the rectangle.</summary>
    public bool Contains(PadPoint cell) => cell.X >= X && cell.X <= Right && cell.Y >= Y && cell.Y <= Bottom;

    /// <summary>The sides that a cell of the rectangle is on.</summary>
    public PadEdges EdgesAt(PadPoint cell)
    {
        if (!Contains(cell))
        {
            return PadEdges.None;
        }

        PadEdges edges = PadEdges.None;
        edges |= cell.X == X ? PadEdges.Left : PadEdges.None;
        edges |= cell.X == Right ? PadEdges.Right : PadEdges.None;
        edges |= cell.Y == Y ? PadEdges.Top : PadEdges.None;
        edges |= cell.Y == Bottom ? PadEdges.Bottom : PadEdges.None;
        return edges;
    }

    /// <summary>The cell of the rectangle without its border that is nearest to a cell; the rectangle is at least 3 by 3.</summary>
    public PadPoint NearestInner(PadPoint cell) =>
        new(Math.Clamp(cell.X, X + 1, Right - 1), Math.Clamp(cell.Y, Y + 1, Bottom - 1));

    /// <summary>The cell of the border that is nearest to a cell, on the given sides.</summary>
    public PadPoint NearestOn(PadEdges edges, PadPoint cell)
    {
        int x = Math.Clamp(cell.X, X, Right);
        int y = Math.Clamp(cell.Y, Y, Bottom);
        x = edges.HasFlag(PadEdges.Left) ? X : edges.HasFlag(PadEdges.Right) ? Right : x;
        y = edges.HasFlag(PadEdges.Top) ? Y : edges.HasFlag(PadEdges.Bottom) ? Bottom : y;
        var nearest = new PadPoint(x, y);
        if (EdgesAt(nearest) != PadEdges.None)
        {
            return nearest;
        }

        // No side was asked for: the nearest of the four.
        int left = x - X;
        int right = Right - x;
        int top = y - Y;
        int bottom = Bottom - y;
        int least = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
        return least == left ? new PadPoint(X, y)
            : least == right ? new PadPoint(Right, y)
            : least == top ? new PadPoint(x, Y) : new PadPoint(x, Bottom);
    }
}
