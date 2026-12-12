using Csvedit.Core.Formulas;
using Shared.Tui;
using Terminal.Gui.App;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    private void SetTargetColumnType()
    {
        IReadOnlyList<int> targets = TargetViewColumns();
        CsvColumnType[] types = Enum.GetValues<CsvColumnType>();
        using var dialog = new ColumnTypeDialog(Ui, types, _model.ColumnTypeOverride(targets[0]));
        if (_menuTarget is { } target) dialog.AnchorTo(target.Bounds);
        Ui.Run(dialog);
        if (dialog.Result is int index)
        {
            CsvColumnType type = types[index];
            string? format = null;
            if (type is CsvColumnType.Date or CsvColumnType.DateTime)
            {
                bool withTime = type == CsvColumnType.DateTime;
                string initial = _model.Data.ColumnType(targets[0]) == type
                    ? _model.Data.DateFormat(targets[0]) ?? (withTime ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd")
                    : withTime ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd";
                format = ColumnDateFormatDialog.Ask(Ui, withTime, initial);
                if (format is null)
                {
                    return;
                }
            }

            _model.SetColumnType(targets, type, format);
            _grid.Redraw();
            RefreshBars();
        }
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
