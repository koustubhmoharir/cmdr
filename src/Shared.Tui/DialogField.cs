using System.Collections.ObjectModel;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>The meaning of a displayed value determines its colour and how it fits.</summary>
public enum FieldKind { Text, File, Folder, Warning, Heading, DirectoryPrefix }

/// <summary>A labelled value, or a standalone line when the label is empty.</summary>
public sealed record DialogField(string Label, string Value, FieldKind Kind = FieldKind.Text, string Suffix = "")
{
    private bool Continuation { get; init; }

    /// <summary>Break long values into aligned rows for dialogs that need to show every character.</summary>
    public static IReadOnlyList<DialogField> Wrap(IReadOnlyList<DialogField> fields, int width)
    {
        int column = fields.Select(f => TextWidth.Columns(f.Label) + 2).DefaultIfEmpty().Max();
        var rows = new List<DialogField>();
        foreach (var field in fields)
        {
            int available = Math.Max(1, width - (field.Label.Length > 0 ? column : 0));
            // Prefer word boundaries for prose. Preserve every character of paths and command lines.
            if (field.Kind == FieldKind.Warning || (field.Kind == FieldKind.Text && field.Label.Length == 0))
            {
                rows.AddRange(TextWidth.Wrap(field.Value, available).Select((line, index) =>
                    field with { Value = line, Continuation = index > 0 }));
                continue;
            }
            int start = 0, used = 0;
            bool path = field.Kind is FieldKind.File or FieldKind.Folder;
            int name = path ? field.Value.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) + 1 : 0;
            int nameWidth = path ? TextWidth.Columns(field.Value[name..]) : 0;
            void AddPart(int end)
            {
                var kind = path && end <= name
                    ? FieldKind.DirectoryPrefix : field.Kind;
                rows.Add(field with { Value = field.Value[start..end], Kind = kind, Continuation = start > 0 });
                start = end;
                used = 0;
            }
            foreach (var (offset, _, size) in TextWidth.Graphemes(field.Value))
            {
                // Start the final segment on a fresh line when it fits there as a unit.
                int needed = offset == name && path ? nameWidth : size;
                if (used > 0 && used + needed > available) AddPart(offset);
                used += size;
            }
            AddPart(field.Value.Length);
        }
        return rows;
    }

    internal void Draw(View view, int width, int labelWidth, Attribute normal, bool selectName = false, bool selected = false)
    {
        int left = width;
        void Write(string text, Color foreground, bool bold = false, bool highlight = false)
        {
            if (left <= 0 || text.Length == 0) return;
            string shown = TextWidth.Truncate(TextWidth.Clean(text), left);
            view.SetAttribute(highlight
                ? SelectionColors.OnOwnColor(foreground, TextStyle.Bold, dimmed: !view.HasFocus)
                : new Attribute(foreground, normal.Background, bold ? normal.Style | TextStyle.Bold : normal.Style));
            view.AddStr(shown);
            left -= TextWidth.Columns(shown);
        }

        if (Label.Length > 0) Write(TextWidth.Fit(Continuation ? "" : Label + ":", labelWidth), PickerColors.Section, true);
        if (Kind is FieldKind.File or FieldKind.Folder)
        {
            int suffixWidth = TextWidth.Columns(Suffix);
            bool showSuffix = suffixWidth + TextWidth.Columns(Path.GetFileName(Value)) <= left;
            var (directory, name) = FilePaths.FitPath(Value, left - (showSuffix ? suffixWidth : 0));
            var defaults = selectName ? view.App?.Driver?.DefaultAttribute : null;
            var nameColor = Kind == FieldKind.File ? PickerColors.Name(normal.Background, defaults) : PickerColors.FolderName(normal.Background, defaults);
            // A filesystem root has no separate name to highlight.
            if (selectName && name.Length == 0) (directory, name) = ("", directory);
            Write(directory, PickerColors.Directory);
            Write(name, nameColor, bold: true, highlight: selectName && selected);
            if (showSuffix) Write(Suffix, normal.Foreground);
        }
        else
        {
            Write(Value, Kind switch
            {
                FieldKind.DirectoryPrefix => PickerColors.Directory,
                FieldKind.Warning => PickerColors.Match(normal.Background),
                FieldKind.Heading => PickerColors.Section,
                _ => normal.Foreground
            }, Kind == FieldKind.Heading);
        }
        view.SetAttribute(normal);
        if (left > 0) view.AddStr(new string(' ', left));
    }

    /// <summary>Fit paths to the row. With <paramref name="selectName"/>, highlight only the selected path's name.</summary>
    public static IListDataSource List(IReadOnlyList<DialogField> fields, bool selectName = false) => new FieldSource(fields, selectName);

    private sealed class FieldSource(IReadOnlyList<DialogField> fields, bool selectName)
        : ListWrapper<string>(new ObservableCollection<string>(fields.Select(f => f.Value))), IListDataSource
    {
        private readonly int _labelWidth = fields.Select(f => TextWidth.Columns(f.Label) + 2).DefaultIfEmpty().Max();

        // The renderer fits rows to the viewport, so the list never needs horizontal scrolling.
        int IListDataSource.MaxItemLength => 0;

        void IListDataSource.Render(ListView list, bool selected, int item, int col, int row, int width, int viewportX)
        {
            list.Move(col, row);
            fields[item].Draw(list, width, _labelWidth,
                selectName ? list.GetAttributeForRole(VisualRole.Normal) : list.GetCurrentAttribute(), selectName, selected);
        }
    }
}

/// <summary>A non-interactive row of a dialog. Give related fields the same value column.</summary>
public sealed class FieldRow(int valueColumn, DialogField field) : View
{
    private DialogField _field = field;
    public DialogField Field
    {
        get => _field;
        set { _field = value; SetNeedsDraw(); }
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        Move(0, 0);
        _field.Draw(this, Viewport.Width, valueColumn, GetAttributeForRole(VisualRole.Normal));
        return true;
    }
}
