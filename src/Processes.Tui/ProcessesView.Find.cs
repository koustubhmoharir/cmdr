using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Processes.Tui;

public sealed partial class ProcessesView
{
    private readonly ListFindRow _findRow;

    internal TextField FindBox => _findRow.Field;
    internal bool FindVisible => _findRow.Visible;
    private bool Filtering => FindBox.HasFocus;
    private string Filter => FindVisible ? FindBox.Text : "";

    private ListFindRow CreateFindRow()
    {
        var row = new ListFindRow(Search, HandleFindKey) { Width = Dim.Fill(2) };
        row.Field.KeyBindings.Remove(Key.F.WithCtrl);
        row.Field.HasFocusChanged += (_, _) => Redraw();
        _message.CanFocus = true;
        return row;
    }

    // The first match is the one to look at. Without a text the view is back, with the cursor on its process.
    private void Search(string text)
    {
        if (!Filtered && _cursor is { } cursor) Reveal(cursor.Key);
        Rebuild(keep: false, toFirst: Filtered);
        EnsureVisible();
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
        if (_cursor is { } cursor) Reveal(cursor.Key);
        Rebuild(keep: false);
        EnsureVisible();
        LeaveFind();
    }

    private bool HandleFindKey(Key key)
    {
        Touch();
        if (key == Key.Esc) { _findRow.Escape(CloseFind); return true; }
        if (key == Key.CursorUp) return true;
        if (key == Key.CursorDown)
        {
            _top = 0;
            MoveTo(0);
            LeaveFind();
            return true;
        }

        if (key == Key.Enter || key == Key.Tab || key == Key.Tab.WithShift) { LeaveFind(); return true; }
        if (key == Key.F.WithCtrl) { OpenFind(); return true; }
        if (HandleCommandKey(key)) return true;
        if (key == Key.PageUp || key == Key.PageDown)
        {
            LeaveFind();
            return !Filtering && HandleKey(key);
        }

        return false;
    }
}
