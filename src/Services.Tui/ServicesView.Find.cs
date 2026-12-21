using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Services.Tui;

public sealed partial class ServicesView
{
    private readonly ListFindRow _findRow;

    internal TextField FindBox => _findRow.Field;
    private bool FindVisible => _findRow.Visible;
    private bool Filtering => FindBox.HasFocus;
    private string Filter => FindBox.Text;

    private ListFindRow CreateFindRow()
    {
        var row = new ListFindRow(_ => Rebuild(), HandleFindKey) { Width = Dim.Fill(2) };
        row.Field.KeyBindings.Remove(Key.F.WithCtrl);
        row.Field.HasFocusChanged += (_, _) => Redraw();
        _message.CanFocus = true;
        return row;
    }

    private void OpenFind()
    {
        _findRow.Visible = true;
        EnsureVisible();
        FindBox.SetFocus();
        Redraw();
    }

    private void LeaveFind()
    {
        _message.SetFocus();
        Redraw();
    }

    private void CloseFind()
    {
        _findRow.Visible = false;
        FindBox.Text = string.Empty;
        Rebuild();
        LeaveFind();
    }

    private bool HandleFindKey(Key key)
    {
        if (key == Key.Esc) { _findRow.Escape(CloseFind); return true; }
        if (key == Key.CursorUp) return true;
        if (key == Key.CursorDown)
        {
            _index = _top = 0;
            EnsureVisible();
            if (Selected != null) _selectionUnit = Selected.Unit;
            LeaveFind();
            return true;
        }
        if (key == Key.Enter || key == Key.Tab || key == Key.Tab.WithShift) { LeaveFind(); return true; }
        if (key == Key.F.WithCtrl) { OpenFind(); return true; }
        if (key == Key.PageUp || key == Key.PageDown)
        {
            LeaveFind();
            return !Filtering && HandleKey(key);
        }
        return false;
    }
}
