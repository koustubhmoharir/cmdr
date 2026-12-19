using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Dbx.Tui;

internal sealed class PickerOutsideClick : IDisposable
{
    private readonly IApplication _app;
    private readonly View _host;
    private readonly View _anchor;
    private readonly ChoicePicker _picker;
    private bool _outsidePress;

    internal PickerOutsideClick(IApplication app, View host, View anchor, ChoicePicker picker)
    {
        _app = app;
        _host = host;
        _anchor = anchor;
        _picker = picker;
        app.Mouse.MouseEvent += OnMouse;
    }

    private void OnMouse(object? sender, Mouse mouse)
    {
        View? view = _host;
        while (view != null && view != _app.TopRunnableView) view = view.SuperView;
        if (view == null || !_picker.IsOpen) return;
        bool outside = !_anchor.FrameToScreen().Contains(mouse.ScreenPosition) && !_picker.ContainsScreenPosition(mouse.ScreenPosition);
        if (mouse.IsPressed) _outsidePress = outside;
        if (outside && mouse.IsSingleDoubleOrTripleClicked)
        {
            mouse.Handled = true;
            _picker.Close();
        }
        else if (_outsidePress && (mouse.IsPressed || mouse.IsReleased)) mouse.Handled = true;
    }

    public void Dispose() => _app.Mouse.MouseEvent -= OnMouse;
}
