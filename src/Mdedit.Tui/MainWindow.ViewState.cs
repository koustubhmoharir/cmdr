using System.Text.Json;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private sealed record ViewState(int Version, string Mode, int Caret, int Top, int SourceTop, int[] Folds, int SourceLeft = 0);

    internal string CaptureViewState() => JsonSerializer.Serialize(new ViewState(1,
        _editing ? "source" : _reading ? "read" : "view",
        _editing ? _editor.CaretOffset : _view.PendingPosition?.Caret ?? _view.CursorOffset,
        _view.PendingPosition?.Top ?? _view.TopOffset, _editor.SavedViewport.Top, _view.FoldedStarts.ToArray(), _editor.SavedViewport.Left));

    internal void RestoreViewState(string state)
    {
        if (state is null || state.Length > 65536) return;
        try
        {
            ViewState? saved = JsonSerializer.Deserialize<ViewState>(state);
            if (saved is not { Version: 1, Folds: not null } || saved.Mode is not ("source" or "read" or "view")) return;
            int length = _editor.Buffer.Text.Length;
            int caret = Math.Clamp(saved.Caret, 0, length);
            int top = Math.Clamp(saved.Top, 0, length);
            if (_renderedVersion != _editor.Version) RenderBuffer();
            var valid = _view.Units.Select(unit => unit.Start).ToHashSet();
            _view.SetFoldedStarts(saved.Folds.Where(valid.Contains));
            _view.SetDocument(_view.Document);
            _editing = saved.Mode == "source";
            _reading = !_editing && (saved.Mode == "read" || !_syntax.CanEditView);
            _view.EditableFormatted = !_reading && !_editing;
            _editor.Visible = _editing;
            _view.Visible = !_editing;
            if (_editing)
            {
                EnterEditFolds();
                _editor.PlaceCaret(caret, null);
                _editor.RestoreViewport(saved.SourceLeft, saved.SourceTop);
            }
            else _view.GoTo(caret, top);
            ShowPosition();
            ShowHints();
            ShowStatus();
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
    }
}
