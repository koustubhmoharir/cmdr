using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class TextInputDialog : Dialog<string?>
{
    private readonly IApplication _app;
    private readonly TextField _field;
    private TextInputDialog(IApplication app, string title, string initial)
    {
        _app = app; Title = title; Width = 50; Height = 5;
        _field = new TextField { X = 0, Y = 0, Width = Dim.Fill(), Text = initial };
        Add(_field);
        var ok = new Button { Text = "_OK" };
        ok.Accepting += (_, e) => { e.Handled = true; Accept(); };
        AddButton(ok);
        _field.SelectAll();
    }
    internal static string? Ask(IApplication app, string title, string initial = "")
    {
        using var dialog = new TextInputDialog(app, title, initial);
        app.Run(dialog);
        return dialog.Result;
    }
    private void Accept() { Result = _field.Text; _app.RequestStop(this); }
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { _app.RequestStop(this); return true; }
        if (key == Key.Enter) { Accept(); return true; }
        return base.OnKeyDown(key);
    }
}
