using Shared.Tui;
using Termex.Lsp;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;

namespace Termex;

internal sealed class CodeOutlineDialog(IApplication app, IReadOnlyList<CodeLocation> items, Position caret)
    : DocumentOutlineDialog(app, items.Count, Current(items, caret),
        items.Max(i => TextWidth.Columns(Label(i)) + 2 + (i.Start.Line + 1).ToString().Length),
        (filter, width) => Rows(items, filter, width))
{
    private static string Label(CodeLocation item)
    {
        var symbol = item.Outline!;
        string name = symbol.Parent is null && !string.IsNullOrEmpty(symbol.Container) ? item.Symbol! : symbol.Name;
        return new string(' ', symbol.Depth * 2) + TextWidth.Clean(name);
    }

    internal static int Current(IReadOnlyList<CodeLocation> items, Position caret)
    {
        static long Offset(Position p) => ((long)p.Line << 32) + p.Character;
        int nearest = 0, inside = -1;
        for (int i = 0; i < items.Count; i++)
        {
            var symbol = items[i].Outline!;
            if (Offset(symbol.Begin ?? items[i].Start) > Offset(caret)) continue;
            nearest = i;
            if (symbol.End is { } end && Offset(caret) < Offset(end) &&
                (inside < 0 || symbol.Depth >= items[inside].Outline!.Depth)) inside = i;
        }
        return inside < 0 ? nearest : inside;
    }

    internal static IReadOnlyList<FilterRow> Rows(IReadOnlyList<CodeLocation> items, string filter, int width)
    {
        var context = new HashSet<OutlineSymbol>(ReferenceEqualityComparer.Instance);
        bool Matches(CodeLocation item) => item.Symbol!.Contains(filter, StringComparison.OrdinalIgnoreCase);
        if (filter.Length > 0)
            foreach (var item in items.Where(Matches))
                for (var parent = item.Outline!.Parent; parent != null && context.Add(parent); parent = parent.Parent) { }

        var rows = new List<FilterRow>();
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var symbol = item.Outline!;
            bool match = Matches(item);
            if (!match && !context.Contains(symbol)) continue;
            string number = (item.Start.Line + 1).ToString();
            if (width < number.Length + 4) number = "";
            string label = TextWidth.Fit(TextWidth.Truncate(Label(item), Math.Max(0, width - number.Length - 2)), width - number.Length) + number;
            rows.Add(new(i, label)
            {
                LineNumber = number,
                IsContext = !match,
                Foreground = symbol.Kind switch
                {
                    2 or 3 or 4 => PickerColors.Section,
                    5 or 10 or 11 or 23 => new Color(0x4E, 0xC9, 0xB0),
                    6 or 9 or 12 => new Color(0xDC, 0xDC, 0xAA),
                    _ => null
                }
            });
        }
        return rows;
    }
}
