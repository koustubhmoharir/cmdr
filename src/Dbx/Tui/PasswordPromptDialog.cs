using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The password prompt of a connection that is saved without its password: the connection's name, the login the connection string gives (when it
/// gives one), and a secret field for the password. OK (also Enter in the field) returns the text as typed, which may be empty for a login with no
/// password; Cancel and Esc return null. OK is the default. The password is drawn only in the secret field.
/// </summary>
/// <remarks>
/// Shaped as <see cref="NamePromptDialog"/>, which it does not reuse: that one applies its text through a callback and shows an error row, and
/// its field is not secret. The text is held only as the result of the dialog: nothing logs it, and no message holds it.
/// </remarks>
internal sealed class PasswordPromptDialog : Dialog<string?>
{
    // The width limit in columns, and the height the dialog asks for: the rows of the name, the login and the field, above the buttons.
    private const int MaxWidth = 60;
    private const int WantedHeight = 7;

    private readonly IApplication _app;
    private readonly TextField _password;

    private PasswordPromptDialog(IApplication app, string connectionName, string? login)
    {
        _app = app;
        Title = "Password";

        // Sized from the screen at every layout, so the dialog follows the terminal when it is resized.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(WantedHeight, _app.Screen.Height)));

        var heading = LiteralLabel.Literal(new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Text = "Password for " + connectionName });
        Add(heading);

        // The login is drawn under the heading when the connection string gives one; the field follows it.
        int fieldRow = 1;
        if (login is not null)
        {
            Add(LiteralLabel.Literal(new Label { X = 0, Y = 1, Width = Dim.Fill(), Height = 1, Text = "Login: " + login }));
            fieldRow = 2;
        }

        const string caption = "Password:";
        Add(LiteralLabel.Literal(new Label { X = 0, Y = fieldRow, Width = caption.Length + 1, Height = 1, Text = caption }));
        _password = new TextField
        {
            X = caption.Length + 1,
            Y = fieldRow,
            Width = Dim.Fill(),
            Height = 1,
            Secret = true,
        };
        Add(_password);

        var cancel = new Button { Text = "Cancel" };
        var ok = new Button { Text = "OK" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(cancel);
        AddButton(ok);

        // Terminal.Gui makes the last button added the default; Enter means OK.
        ok.IsDefault = true;
        cancel.IsDefault = false;
        _password.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The secret field, for the tests.</summary>
    internal TextField PasswordField => _password;

    /// <summary>
    /// Shows the prompt and returns the password as typed, or <c>null</c> when the prompt was cancelled. An empty text is a password that is empty.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="connectionName">The name of the connection, shown in the heading.</param>
    /// <param name="login">The login the connection string gives, shown as a row when it is not null.</param>
    public static string? Ask(IApplication app, string connectionName, string? login)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(connectionName);
        using var dialog = new PasswordPromptDialog(app, connectionName, login);
        app.Run(dialog);
        return dialog.Result;
    }

    /// <summary>
    /// Esc cancels as Cancel does. Enter in the field reaches OnAccepting, which returns the text as OK does.
    /// </summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>OK, or Enter in the field: returns the text and closes.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        Result = _password.Text;
        _app.RequestStop(this);
        return true;
    }

    // Ends without a password: the result is null.
    private void Cancel()
    {
        Result = null;
        _app.RequestStop(this);
    }
}
