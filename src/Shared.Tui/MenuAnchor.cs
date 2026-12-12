using System.Drawing;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>A view that draws its own selection can identify the screen area a menu should avoid.</summary>
public interface IMenuAnchor
{
    /// <summary>The visible selection in screen coordinates, or null when no item is visible.</summary>
    Rectangle? MenuBounds { get; }
}

internal static class MenuAnchor
{
    internal static Point Place(Rectangle anchor, int screenWidth, int screenHeight, int width, int height)
    {
        int maxX = Math.Max(0, screenWidth - width), maxY = Math.Max(0, screenHeight - height);
        int x = Math.Clamp(anchor.Left, 0, maxX), y;
        if (anchor.Bottom + height <= screenHeight) y = anchor.Bottom;
        else if (anchor.Top >= height) y = anchor.Top - height;
        else if (anchor.Right + width <= screenWidth) { x = anchor.Right; y = Math.Clamp(anchor.Top, 0, maxY); }
        else if (anchor.Left >= width) { x = anchor.Left - width; y = Math.Clamp(anchor.Top, 0, maxY); }
        else y = Math.Clamp(anchor.Bottom, 0, maxY);
        return new System.Drawing.Point(x, Math.Clamp(y, 0, maxY));
    }

    internal static Rectangle? Focused(IApplication app)
    {
        if (app.TopRunnableView is not View top || top.MostFocused is not { } focus) return null;
        if (focus is DataGrid grid && grid.Model?.Position is { } position)
            return grid.VisibleCellBounds(position.Row, position.Column);
        Rectangle viewport = focus.ViewportToScreen();
        if (focus is IMenuAnchor { MenuBounds: { } bounds } && viewport.IntersectsWith(bounds)) return bounds;
        if (focus is ListView { SelectedItem: int item } list && item >= list.Viewport.Y && item < list.Viewport.Bottom)
            return new Rectangle(viewport.Left, viewport.Top + item - list.Viewport.Y, viewport.Width, 1);
        if (focus.Cursor.Position is Point point && viewport.Contains(point))
            return new Rectangle(point, new Size(1, 1));
        return viewport.IsEmpty ? null : new Rectangle(viewport.Left, viewport.Top, viewport.Width, 1);
    }
}
