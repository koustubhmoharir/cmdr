using Terminal.Gui.App;

namespace Shared.Tui;

/// <summary>A tab-scoped outline with a stable width based on the unfiltered document.</summary>
public abstract class DocumentOutlineDialog(IApplication app, int count, int initial, int widest,
    Func<string, int, IReadOnlyList<FilterRow>> rows)
    : FilterListDialog(app, "Outline", MinWidth, count, initial, rows)
{
    public const int MinWidth = 60;
    protected override int DesiredWidth(int available) =>
        Math.Max(MinWidth, widest + SidePadding + GetAdornmentsThickness().Horizontal);
}
