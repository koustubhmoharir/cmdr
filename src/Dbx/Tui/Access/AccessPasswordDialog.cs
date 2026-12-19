using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

internal sealed class AccessPasswordDialog : Dialog<string?>
{
    private readonly IApplication _app;
    private readonly TextField _password;
    private readonly TextField _confirmation;
    private readonly Label _error;

    private AccessPasswordDialog(IApplication app, string title)
    {
        _app = app;
        Title = title;
        Width = Dim.Func(_ => Math.Max(1, Math.Min(60, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(8, app.Screen.Height)));
        Add(new Label { X = 0, Y = 0, Text = "Password:" }, new Label { X = 0, Y = 1, Text = "Confirm:" });
        _password = new TextField { X = 11, Y = 0, Width = Dim.Fill(), Secret = true };
        _confirmation = new TextField { X = 11, Y = 1, Width = Dim.Fill(), Secret = true };
        _error = new Label { X = 0, Y = 2, Width = Dim.Fill(), Height = 1 };
        Add(_password, _confirmation, _error);
        var cancel = new Button { Text = "Cancel" };
        var ok = new Button { Text = "OK" };
        cancel.Accepting += (_, e) => { e.Handled = true; Cancel(); };
        AddButton(cancel);
        AddButton(ok);
        ok.IsDefault = true;
        cancel.IsDefault = false;
        _password.SetFocus();
        TabRing.Attach(this);
    }

    public static string? Ask(IApplication app, string title)
    {
        using var dialog = new AccessPasswordDialog(app, title);
        app.Run(dialog);
        return dialog.Result;
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }
        return base.OnKeyDown(key);
    }

    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        if (string.IsNullOrEmpty(_password.Text) || _password.Text != _confirmation.Text)
        {
            _error.Text = "Enter a nonempty password and matching confirmation.";
            return true;
        }
        Result = _password.Text;
        _app.RequestStop(this);
        return true;
    }

    private void Cancel()
    {
        Result = null;
        _app.RequestStop(this);
    }
}
