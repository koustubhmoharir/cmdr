using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private SourceEditor? _fragmentEditor;
    private Label? _fragmentHint;
    private int _fragmentStart;
    private int _fragmentEnd;
    private int _fragmentVersion;

    // A local editor owns only its source interval. The document remains rendered around it.
    private bool EditLocalSource() => OpenFragment(link: false);

    private bool OpenFragment(bool link)
    {
        if (_editing || _reading || !_syntax.CanEditView || _fragmentEditor is not null || _cellField is not null ||
            _view.CursorOnFoldedHead || _view.TableCellAtCaret() is not null || _view.Pending is not null)
            return false;

        RenderDocument document = _view.Document;
        int start, end;
        if (link)
        {
            if (_view.CaretLink is not { } target) return false;
            start = target.Start;
            end = target.End;
        }
        else
        {
            int first = _view.SelectionRange?.Start ?? _view.CursorOffset;
            int last = _view.SelectionRange?.End ?? first + 1;
            var blocks = document.Blocks.Where(b => b.Start < last && b.End > first).ToArray();
            if (blocks.Length == 0 && _view.SelectionRange is null)
                blocks = document.Blocks.Where(b => b.End == first).TakeLast(1).ToArray();
            if (blocks.Length == 0 || blocks.Any(b => b.Table is not null)) return false;
            start = blocks.Min(b => b.Start);
            end = blocks.Max(b => b.End);
        }

        return OpenSourceRange(start, end);
    }

    private bool OpenSourceRange(int start, int end)
    {
        if (_fragmentEditor is not null || _reading || _editing) return false;
        RenderDocument document = _view.Document;
        if (start < 0 || end <= start || end > document.Text.Length || document.Text != _editor.Buffer.Text) return false;
        if (_view.Units.Any(unit => _view.IsFolded(unit) && unit.Start < end && document.Blocks[unit.EndBlock - 1].End > start)) return false;
        int height = Math.Min(6, _view.Viewport.Height - 1);
        if (height < 1 || _view.Viewport.Width < 1) return false;
        int row = Math.Clamp(_view.ScreenToViewport(_view.CursorScreenPosition).Y, 0, _view.Viewport.Height - height - 1);
        EndRun();
        _fragmentStart = start;
        _fragmentEnd = end;
        _fragmentVersion = _editor.Version;
        var field = new SourceEditor(_editor.HighlightingDefinition) { X = 0, Y = row + 1, Width = Dim.Fill(), Height = height, LineBreak = _editor.LineBreak };
        field.Text = document.Text[start..end];
        field.Buffer.UndoStack.ClearAll();
        field.PlaceCaret(Math.Clamp(_view.CursorOffset - start, 0, end - start), null);
        field.KeyDown += FragmentKeyDown;
        _view.MouseEvent += FragmentViewMouse;
        _fragmentEditor = field;
        _fragmentHint = new Label { X = 0, Y = row, Width = Dim.Fill(), Height = 1, Text = "Edit source  Ctrl+Enter: apply  Esc: cancel" };
        _fragmentHint.MouseEvent += FragmentHintMouse;
        _view.Add(_fragmentHint, field);
        field.SetFocus();
        return true;
    }

    private void FragmentHintMouse(object? sender, Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } point || _fragmentHint is null) return;
        mouse.Handled = true;
        string hint = _fragmentHint.Text;
        int apply = hint.IndexOf("Ctrl+Enter", StringComparison.Ordinal);
        int cancel = hint.IndexOf("Esc", StringComparison.Ordinal);
        if (point.X >= cancel && point.X < hint.Length) CloseFragment(false);
        else if (point.X >= apply && point.X < cancel - 2) CloseFragment(true);
        else _fragmentEditor?.SetFocus();
    }

    private void FragmentViewMouse(object? sender, Mouse mouse)
    {
        // Clicks outside the editor do not move the rendered caret underneath it.
        mouse.Handled = true;
        _fragmentEditor?.SetFocus();
    }

    private void FragmentKeyDown(object? sender, Key key)
    {
        if (key == Key.Esc || key == Key.Enter.WithCtrl || key == LineFeedKey)
        {
            key.Handled = true;
            CloseFragment(key != Key.Esc);
        }
    }

    private bool CommitFragment() => _fragmentEditor is null || CloseFragment(apply: true);

    private bool CloseFragment(bool apply)
    {
        if (_fragmentEditor is not { } field) return true;
        string text = field.Buffer.Text;
        int caret = _fragmentStart + field.CaretOffset;
        _fragmentEditor = null;
        field.KeyDown -= FragmentKeyDown;
        _view.MouseEvent -= FragmentViewMouse;
        _view.Remove(field);
        field.Dispose();
        if (_fragmentHint is { } hint)
        {
            hint.MouseEvent -= FragmentHintMouse;
            _fragmentHint = null;
            _view.Remove(hint);
            hint.Dispose();
        }
        _view.SetFocus();
        if (!apply) return true;
        if (_editor.Version != _fragmentVersion)
        {
            ShowMessage("The text changed; no source was written", error: true);
            return false;
        }
        if (text == _editor.Buffer.Text[_fragmentStart.._fragmentEnd]) return true;
        ApplyViewEdit(new ViewEditResult.Replacement(_fragmentStart, _fragmentEnd - _fragmentStart, text, caret), RunKind.Structure, shared: null, typedSpace: false);
        EndRun();
        return true;
    }
}
