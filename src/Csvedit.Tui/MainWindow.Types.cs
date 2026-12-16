using Csvedit.Core.Formulas;
using Shared.Tui;
using Terminal.Gui.App;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    // The type list is in this window's tab. A date type asks its format next (in the tab too), and the type is set when the format is given.
    private void SetTargetColumnType()
    {
        IReadOnlyList<int> targets = TargetViewColumns();
        CsvColumnType[] types = Enum.GetValues<CsvColumnType>();
        var dialog = new ColumnTypeDialog(Ui, types, _model.ColumnTypeOverride(targets[0]));
        if (_menuTarget is { } target) dialog.AnchorTo(target.Bounds);
        DialogScope.Show(Ui, this, dialog, chosen => ColumnTypeChosen(chosen.Result, types, targets));
    }

    private void ColumnTypeChosen(int? index, CsvColumnType[] types, IReadOnlyList<int> targets)
    {
        if (_disposed || index is not int chosen)
        {
            return;
        }

        CsvColumnType type = types[chosen];
        if (type is CsvColumnType.Date or CsvColumnType.DateTime)
        {
            bool withTime = type == CsvColumnType.DateTime;
            string initial = _model.Data.ColumnType(targets[0]) == type
                ? _model.Data.DateFormat(targets[0]) ?? (withTime ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd")
                : withTime ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd";
            ColumnDateFormatDialog.Ask(Ui, this, withTime, initial, format =>
            {
                if (format is not null)
                {
                    SetColumnType(targets, type, format);
                }
            });
            return;
        }

        SetColumnType(targets, type, null);
    }

    private void SetColumnType(IReadOnlyList<int> targets, CsvColumnType type, string? format)
    {
        if (_disposed)
        {
            return;
        }

        _model.SetColumnType(targets, type, format);
        _grid.Redraw();
        RefreshBars();
    }

    private sealed class ColumnTypeDialog : FilterListDialog
    {
        internal ColumnTypeDialog(IApplication app, CsvColumnType[] types, CsvColumnType current)
            : base(app, "Set column type", 60, types.Length, Array.IndexOf(types, current),
                (filter, _) => types.Select((type, index) => new FilterRow(index, type.ToString()))
                    .Where(row => row.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray(),
                singleClickAccepts: true)
        {
        }
    }
}
