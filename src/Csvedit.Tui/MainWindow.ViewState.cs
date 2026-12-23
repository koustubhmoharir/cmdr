using System.Text.Json;
using Csvedit.Core.Formulas;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    private sealed record ViewState(int Version, int Row, ColumnId Column, int FirstRow, int FirstColumn, int FirstRightColumn, int? Separator, int Frozen);
    private ViewState? _pendingViewState;

    internal string CaptureViewState()
    {
        if (_pendingViewState is { } pending) return JsonSerializer.Serialize(pending);
        var p = _model.Position;
        ColumnId column = _model.Map.Count == 0 ? ColumnId.File(0) : _model.Map[Math.Clamp(p.Column, 0, _model.Map.Count - 1)];
        return JsonSerializer.Serialize(new ViewState(1, p.Row, column, p.FirstRow, p.FirstColumn,
            p.FirstRightColumn, p.PinnedSeparatorX, _model.FrozenFileColumns));
    }

    internal void RestoreViewState(string state)
    {
        if (state is null || state.Length > 16384) return;
        try
        {
            ViewState? saved = JsonSerializer.Deserialize<ViewState>(state);
            if (saved is not { Version: 1 } || saved.Row < 0 || saved.Column.Index < 0 || saved.Frozen < 0) return;
            _pendingViewState = saved;
            _pendingCursor = (saved.Row, saved.Column);
            _pendingFrozen = saved.Frozen;
            ApplyPending();
            ApplyViewState();
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
    }

    private void CancelRestoredPosition()
    {
        if (_pendingViewState is null) return;
        _pendingViewState = null;
        _pendingCursor = null;
        _pendingFrozen = null;
    }

    private void ApplyViewState()
    {
        if (_pendingViewState is not { } saved || _pendingCursor is not null || _pendingFrozen is not null) return;
        var p = _model.Position;
        p.FirstRow = Math.Clamp(saved.FirstRow, 0, Math.Max(0, _model.Layout.RowCount - 1));
        p.FirstColumn = Math.Clamp(saved.FirstColumn, 0, Math.Max(0, _model.Map.Count - 1));
        p.FirstRightColumn = Math.Clamp(saved.FirstRightColumn, 0, Math.Max(0, _model.Map.Count - 1));
        p.PinnedSeparatorX = saved.Separator is { } x ? Math.Clamp(x, 0, 10000) : null;
        _pendingViewState = null;
        _grid.Redraw();
    }
}
