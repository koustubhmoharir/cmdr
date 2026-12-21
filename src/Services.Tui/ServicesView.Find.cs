using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Services.Tui;

public sealed partial class ServicesView
{
    private View _findRow = null!;
    private FindField _find = null!;

    internal TextField FindBox => _find;
    private bool FindVisible => _findRow.Visible;
    private bool Filtering => _find.HasFocus;
    private string Filter => _find.Text ?? string.Empty;

    private void InitializeFind()
    {
        _find = new FindField(HandleFindKey) { X = 6, Y = 0, Width = Dim.Fill(), Height = 1, Autocomplete = null };
        _find.KeyBindings.Remove(Key.F.WithCtrl);
        TextFieldCopy.SendToTerminal(_find);
        _findRow = new View { X = 0, Y = 1, Width = Dim.Fill(2), Height = 1, Visible = false, CanFocus = true };
        _findRow.Add(new Label { X = 0, Y = 0, Width = 6, Height = 1, Text = "Find: " }, _find);
        _find.ValueChanged += (_, _) => { if (FindVisible) Rebuild(); };
        _find.HasFocusChanged += (_, _) => Redraw();
        _message.CanFocus = true;
        Add(_findRow);
    }

    private void OpenFind()
    {
        _findRow.Visible = true;
        EnsureVisible();
        _find.SetFocus();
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
        _find.Text = string.Empty;
        Rebuild();
        LeaveFind();
        EnsureVisible();
        Redraw();
    }

    private bool HandleFindKey(Key key)
    {
        if (key == Key.Esc) { CloseFind(); return true; }
        if (key == Key.Enter) { LeaveFind(); return true; }
        if (key == Key.F.WithCtrl) { OpenFind(); return true; }
        if (key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown)
        {
            LeaveFind();
            return HandleKey(key);
        }
        return false;
    }

    private sealed class FindField(Func<Key, bool> handleKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => handleKey(key) || base.OnKeyDown(key);
    }
}
