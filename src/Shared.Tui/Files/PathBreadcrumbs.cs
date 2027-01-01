using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Files;

internal sealed record BreadcrumbPiece(int X, string Text, string? Path, bool Current);

/// <summary>
/// A path as its folders, one after another, each of which a click goes to. A path too long for the row drops its first folders. A click elsewhere on
/// the row asks to type a path.
/// </summary>
public sealed class PathBreadcrumbs : View
{
    private string _path = string.Empty;
    private string? _root;
    private bool _active;
    /// <summary>Raised with the path of the folder clicked.</summary>
    public event Action<string>? Navigate;

    /// <summary>Raised by a click on the row outside the folders.</summary>
    public event Action? EditRequested;

    /// <summary>
    /// The column from which on a click is left to the view that the row is in, or null when the whole row is the path's. For a row that has
    /// something else drawn over its blank end.
    /// </summary>
    public int? ClickEnd { get; set; }

    /// <summary>Creates an empty row. It never takes the focus.</summary>
    public PathBreadcrumbs() => CanFocus = false;

    /// <summary>Whether the row is drawn on the background of its view, as in a dialog, instead of the terminal's default one.</summary>
    public bool OnViewBackground { get; init; }

    /// <summary>
    /// Shows a path. With a root, the path is below it, and the root is the first crumb, named by its file name: an archive's file, whose folders are
    /// the crumbs after it.
    /// </summary>
    /// <param name="path">The path shown.</param>
    /// <param name="active">Whether the pane is the active one.</param>
    /// <param name="root">The path of the first crumb, or null for the path's own root.</param>
    public void ShowPath(string path, bool active, string? root = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        _path = path;
        _root = root;
        _active = active;
        SetNeedsDraw();
    }

    /// <summary>The column after the last folder of the path shown, in a row of the given width, or 0 when the row shows none.</summary>
    /// <param name="width">The columns of the row, which is given since the view may not be laid out to it yet.</param>
    public int ContentEnd(int width) =>
        Layout(_path, width, _root) is [.., var last] ? last.X + TextWidth.Columns(last.Text) : 0;

    internal static IReadOnlyList<BreadcrumbPiece> Layout(string path, int width, string? root = null)
    {
        var result = new List<BreadcrumbPiece>();
        if (width <= 2 || string.IsNullOrEmpty(path)) return result;
        var parts = new List<(string Label, string Path)>();
        if (root is not null && path.StartsWith(root, StringComparison.Ordinal) && (path.Length == root.Length || path[root.Length] == Path.DirectorySeparatorChar))
        {
            parts.Add((Path.GetFileName(root), root));
            string below = path[root.Length..];
            string current = root;
            foreach (string part in below.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                parts.Add((part, current));
            }
        }
        else
        {
            string rootPart = Path.GetPathRoot(path) ?? string.Empty;
            parts.Add((rootPart, rootPart));
            string current = rootPart;
            foreach (string part in path[rootPart.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                parts.Add((part, current));
            }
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
        Color background = OnViewBackground ? GetAttributeForRole(VisualRole.Normal).Background : Color.None;
        var normal = new Attribute(_active ? PickerColors.Name(background, defaults) : PickerColors.Directory, background);
        var accent = new Attribute(_active ? PickerColors.FolderName(background, defaults) : PickerColors.Directory, background);
        Move(0, 0);
        SetAttribute(normal);
        AddStr(new string(' ', width));
        foreach (var piece in Layout(_path, width, _root))
        {
            Move(piece.X, 0);
            SetAttribute(piece.Current ? accent : normal);
            AddStr(piece.Text);
        }
        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } p || p.X >= ClickEnd) return base.OnMouseEvent(mouse);
        var piece = Layout(_path, Viewport.Width, _root).FirstOrDefault(item =>
            item.Path is not null && p.X >= item.X && p.X < item.X + TextWidth.Columns(item.Text));
        if (piece?.Path is { } path) Navigate?.Invoke(path); else EditRequested?.Invoke();
        return true;
    }
}
