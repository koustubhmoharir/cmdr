using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

internal sealed record BreadcrumbPiece(int X, string Text, string? Path, bool Current);

internal sealed class BrowserBreadcrumbs : View
{
    private string _path = string.Empty;
    private bool _active;
    internal event Action<string>? Navigate;
    internal event Action? EditRequested;

    internal BrowserBreadcrumbs() => CanFocus = false;

    internal void ShowPath(string path, bool active)
    {
        ArgumentNullException.ThrowIfNull(path);
        _path = path;
        _active = active;
        SetNeedsDraw();
    }

    internal static IReadOnlyList<BreadcrumbPiece> Layout(string path, int width)
    {
        var result = new List<BreadcrumbPiece>();
        if (width <= 2 || string.IsNullOrEmpty(path)) return result;
        string root = Path.GetPathRoot(path) ?? string.Empty;
        var parts = new List<(string Label, string Path)> { (root, root) };
        string current = root;
        foreach (string part in path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            parts.Add((part, current));
        }
        int room = width - 2;
        const string separator = " › ";
        int start = parts.Count - 1;
        int used = TextWidth.Columns(parts[start].Label);
        while (start > 0 && used + TextWidth.Columns(separator) + TextWidth.Columns(parts[start - 1].Label) <= room)
        {
            used += TextWidth.Columns(separator) + TextWidth.Columns(parts[--start].Label);
        }
        // Make room for the ellipsis without losing the current folder.
        while (start > 0 && start < parts.Count - 1 && used + 2 > room)
        {
            used -= TextWidth.Columns(parts[start].Label) + TextWidth.Columns(separator);
            start++;
        }
        int x = 1;
        if (start > 0 && room > 2)
        {
            result.Add(new(x, "… ", null, false));
            x += 2;
        }
        for (int i = start; i < parts.Count; i++)
        {
            if (i > start)
            {
                result.Add(new(x, separator, null, false));
                x += TextWidth.Columns(separator);
            }
            string label = FilePaths.CutMiddle(parts[i].Label, width - 1 - x);
            if (label.Length > 0) result.Add(new(x, label, parts[i].Path, i == parts.Count - 1));
            x += TextWidth.Columns(label);
        }
        return result;
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        if (width <= 0) return true;
        var defaults = App?.Driver?.DefaultAttribute;
        var normal = new Attribute(_active ? PickerColors.Name(Color.None, defaults) : PickerColors.Directory, Color.None);
        var accent = new Attribute(_active ? PickerColors.FolderName(Color.None, defaults) : PickerColors.Directory, Color.None);
        Move(0, 0);
        SetAttribute(normal);
        AddStr(new string(' ', width));
        foreach (var piece in Layout(_path, width))
        {
            Move(piece.X, 0);
            SetAttribute(piece.Current ? accent : normal);
            AddStr(piece.Text);
        }
        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } p) return base.OnMouseEvent(mouse);
        var piece = Layout(_path, Viewport.Width).FirstOrDefault(item =>
            item.Path is not null && p.X >= item.X && p.X < item.X + TextWidth.Columns(item.Text));
        if (piece?.Path is { } path) Navigate?.Invoke(path); else EditRequested?.Invoke();
        return true;
    }
}
