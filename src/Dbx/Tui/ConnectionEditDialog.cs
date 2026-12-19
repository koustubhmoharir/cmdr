using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>What a saved edit gives back: the configuration as saved, the connection's name in it (the new name after a rename), and the password typed
/// for the session when it was not saved (null when none).</summary>
/// <param name="Config">The configuration as saved.</param>
/// <param name="Name">The connection's name in the saved configuration.</param>
/// <param name="Password">The password typed in a connection that is saved without it, for the session only; null when the password is saved or none was typed.</param>
internal sealed record ConnectionEditResult(DbxConfig Config, string Name, SessionPassword? Password = null);

/// <summary>
/// The add and edit dialog of a connection: Name, Provider, Connection string, and the password typed or as a secret reference. In the password
/// mode a <b>Save password</b> box says whether the password is written into the string; unchecked, the string keeps no password and the password
/// typed (if any) is held for the session only, so the connection asks for it when it opens. <b>Test</b> (also Ctrl+T, whichever field has the
/// focus) runs the connection through <see cref="ConnectingDialog"/> without saving, asking for a password first when the connection needs one and
/// none is saved. <b>OK</b> (also Enter in a field) saves through the configuration editor; an error stays in the message line and the dialog stays
/// open. Esc and <b>Cancel</b> end without a result. A password pasted into the connection string, or left in it when that field loses the focus,
/// moves to the password field.
/// </summary>
/// <remarks>
/// The form is computed by <see cref="ConnectionDraft"/>. The connection string of an edit starts as its masked text, so a hidden password stays
/// as it is; the password field is empty for no change. The Save password box starts checked for an edit whose string gives a password, and
/// unchecked for an add. The password is never drawn outside a secret field, and the message line shows only the messages of the configuration
/// editor, the draft and the tester, none of which hold a secret.
/// </remarks>
internal sealed class ConnectionEditDialog : Dialog<ConnectionEditResult?>
{
    // The width of the form in columns, and the column where the fields start after the captions.
    private const int MaxWidth = 72;
    private const int FieldX = 18;
    private const int MaxHeight = 15;

    private readonly IApplication _app;
    private readonly DbxConfig _config;
    private readonly ConnectionSpec? _existing;
    private readonly IConnectionTester _tester;
    private readonly TextField _name;
    private readonly ChoiceBox _provider;
    private readonly TextField _connection;
    private readonly OptionSelector _mode;
    private readonly TextField _password;
    private readonly Label _passwordCaption;
    private readonly CheckBox _savePassword;
    private readonly Label _explanation;
    private readonly Label _message;
    private readonly Button _testButton;
    private readonly Button _okButton;

    // The keyword a password was taken out of the connection string with; the password is written back under it. Null for none.
    private string? _passwordKeyword;

    /// <summary>Creates the dialog for a new connection, or for an edit of <paramref name="existing"/>. It is shown when it is run.</summary>
    /// <param name="app">The running application: the dialogs it opens run on it.</param>
    /// <param name="config">The configuration the connection is saved in (its path).</param>
    /// <param name="existing">The connection to edit, or <c>null</c> for an add.</param>
    /// <param name="tester">Tests the connection for the Test button.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="existing"/> is <c>null</c>.</exception>
    public ConnectionEditDialog(IApplication app, DbxConfig config, ConnectionSpec? existing, IConnectionTester tester)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(tester);
        _app = app;
        _config = config;
        _existing = existing;
        _tester = tester;

        Title = existing is null ? "Add connection" : "Edit connection";
        Width = Dim.Func(_ => Math.Min(MaxWidth, app.Screen.Width));
        Height = Dim.Func(_ => Math.Min(MaxHeight, app.Screen.Height));

        _name = Field(0, existing?.Name ?? string.Empty);

        int initialProvider = Math.Max(0, KnownProviders.All.ToList().FindIndex(
            provider => existing is not null && string.Equals(provider.InvariantName, existing.ProviderInfo.InvariantName, StringComparison.OrdinalIgnoreCase)));
        _provider = new ChoiceBox(ProviderLabels(), initialProvider) { X = FieldX, Y = 1, Width = Dim.Fill() };

        // The stored string starts masked: the hidden password is kept by ConnectionDraft unless a new one is typed.
        _connection = Field(2, existing is null ? string.Empty : ConnectionStringMask.Mask(existing.ProviderInfo, existing.ConnectionString));

        _mode = Choice(3, ["Password", "Secret reference"], 0);
        _passwordCaption = Caption("Password", 4);
        _password = new TextField { X = FieldX, Y = 4, Width = Dim.Fill(), Secret = true };

        // Checked for an edit whose string gives a password (a plain one or a secret placeholder); unchecked for an add and for an edit without one.
        _savePassword = new CheckBox
        {
            X = FieldX,
            Y = 5,
            Text = "Save password",
            Value = existing is not null && ConnectionDraft.HasStoredPassword(existing.ProviderInfo, existing.ConnectionString)
                ? CheckState.Checked
                : CheckState.UnChecked,
        };
        // Two rows, wrapped: the unsaved explanation is longer than the field column of the 72-column form. The message line starts below them.
        _explanation = LiteralLabel.Literal(new Label { X = FieldX, Y = 6, Width = Dim.Fill(), Height = 2, Text = string.Empty });
        _explanation.TextFormatter.WordWrap = true;
        _message = LiteralLabel.Literal(new Label { X = 0, Y = 8, Width = Dim.Fill(), Height = 2, Text = string.Empty });
        _message.TextFormatter.WordWrap = true;

        _mode.ValueChanged += (_, _) => ModeChanged();
        _savePassword.ValueChanged += (_, _) => UpdateSavePassword();

        // A password that is pasted into the connection string, or that the field keeps when it loses the focus, moves to the password field.
        // Typing does not: a password is taken only when the text arrives whole.
        _connection.Pasted += (_, _) => TakePassword();
        _connection.HasFocusChanged += (_, _) =>
        {
            if (!_connection.HasFocus)
            {
                TakePassword();
            }
        };

        // No letter is a hotkey here: the dialog and its selectors assign none, so a letter typed in a field reaches the field.
        AssignHotKeys = false;
        _mode.AssignHotKeys = false;

        Add(Caption("Name", 0), _name, Caption("Provider", 1), _provider, Caption("Connection string", 2), _connection,
            Caption("Password as", 3), _mode, _passwordCaption, _password, _savePassword, _explanation, _message);
        UpdateSavePassword();

        // Buttons in the order Test, Cancel, OK. They have no mnemonic: a letter typed in a field must reach the field, not a button.
        _testButton = new Button { Text = "^T Test" };
        var cancel = new Button { Text = "Cancel" };
        _okButton = new Button { Text = "OK" };
        _testButton.Accepting += (_, e) =>
        {
            e.Handled = true;
            RunTest();
        };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(_testButton);
        AddButton(cancel);
        AddButton(_okButton);

        // Attached last, so that the provider's drop-down is drawn over the rows below it.
        _provider.Attach(this);
        _app.Mouse.MouseEvent += OnProviderOutsideMouse;

        // Terminal.Gui makes the last button the default; Enter must mean OK.
        _okButton.IsDefault = true;
        _testButton.IsDefault = false;
        cancel.IsDefault = false;
        TabRing.Attach(this);
    }

    /// <summary>The name field.</summary>
    internal TextField NameField => _name;

    /// <summary>The provider choice, a drop-down: its <see cref="ChoiceBox.Index"/> is the index in <see cref="KnownProviders.All"/>.</summary>
    internal ChoiceBox ProviderChoice => _provider;

    /// <summary>The connection string field.</summary>
    internal TextField ConnectionField => _connection;

    /// <summary>The password choice: 0 for <c>Password</c>, 1 for <c>Secret reference</c>.</summary>
    internal OptionSelector ModeChoice => _mode;

    /// <summary>The password field, which is a secret field in <c>Password</c> mode.</summary>
    internal TextField PasswordField => _password;

    /// <summary>The Save password box: shown in the password mode only. Checked, the password is written into the string; unchecked, it is not saved.</summary>
    internal CheckBox SavePasswordBox => _savePassword;

    /// <summary>The message line: the problem, or the result of a test. Empty when there is none.</summary>
    internal string Message => _message.Text;

    /// <summary>The explanation line under the password field, for the tests.</summary>
    internal string Explanation => _explanation.Text;

    /// <summary>
    /// Shows the dialog and returns the saved connection, or <c>null</c> when the dialog was cancelled.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="config">The configuration the connection is saved in.</param>
    /// <param name="existing">The connection to edit, or <c>null</c> to add one.</param>
    /// <param name="tester">Tests the connection for the Test button.</param>
    public static ConnectionEditResult? Ask(IApplication app, DbxConfig config, ConnectionSpec? existing, IConnectionTester tester)
    {
        using var dialog = new ConnectionEditDialog(app, config, existing, tester);
        app.Run(dialog);
        return dialog.Result;
    }

    private bool _outsideProviderPress;

    private void OnProviderOutsideMouse(object? sender, Mouse mouse)
    {
        var picker = _provider.Picker!;
        if (_app.TopRunnableView != this || !picker.IsOpen) return;
        bool outside = !_provider.FrameToScreen().Contains(mouse.ScreenPosition)
            && !picker.ContainsScreenPosition(mouse.ScreenPosition);
        if (mouse.IsPressed) _outsideProviderPress = outside;
        if (outside && mouse.IsSingleDoubleOrTripleClicked)
        {
            mouse.Handled = true;
            picker.Close();
        }
        else if (_outsideProviderPress && (mouse.IsPressed || mouse.IsReleased)) mouse.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _app.Mouse.MouseEvent -= OnProviderOutsideMouse;
        base.Dispose(disposing);
    }

    /// <summary>
    /// Esc cancels as Cancel does. Ctrl+T tests as Test does. Enter in a field reaches OnAccepting, which saves as OK does. The keys come here
    /// after the focused field has had them: a text field binds no Ctrl+T, so it reaches the dialog.
    /// </summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        if (key == Key.T.WithCtrl)
        {
            RunTest();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>OK, or Enter in a field: save, and close only when the save succeeds.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        Save();
        return true;
    }

    // Ends without a result.
    private void Cancel()
    {
        Result = null;
        _app.RequestStop(this);
    }

    // Changing the password kind clears the field: a typed password must not stay in a plain field, and a reference must not stay in a secret one.
    private void ModeChanged()
    {
        _password.Text = string.Empty;
        _password.Secret = _mode.Value == 0;
        _passwordCaption.Text = _mode.Value == 0 ? "Password" : "Reference";
        _message.Text = string.Empty;
        UpdateSavePassword();
    }

    // The Save password box is shown in the password mode only, and the explanation says what the box does to the string: with the box off the
    // password is not saved. A secret reference is always saved, so its mode keeps the explanation of a password that is saved.
    private void UpdateSavePassword()
    {
        bool passwordMode = _mode.Value == 0;
        _savePassword.Visible = passwordMode;
        _explanation.Text = passwordMode && _savePassword.Value != CheckState.Checked
            ? "Not saved: dbx asks for the password when the connection opens."
            : "Empty keeps the password in the connection string.";
    }

    // Test: builds the connection from the fields without saving it, and runs it through the connecting window. A connection that needs a password
    // which is not given asks for it first; Cancel there leaves the dialog as it was. The result goes to the message line.
    private void RunTest()
    {
        if (!ComputeDraft(out DraftResult draft, out ProviderInfo provider))
        {
            ShowError(draft.Error!);
            return;
        }

        string name = _name.Text.Length == 0 ? "new connection" : _name.Text;
        ConnectionSpec typed = new(
            name,
            provider.InvariantName,
            provider,
            draft.ConnectionString!,
            _existing?.Variables ?? [],
            _existing?.Queries ?? [])
        {
            Password = draft.SessionPassword,
        };
        ConnectionSpec? spec = PasswordPrompt.Prepare(_app, typed);
        if (spec is null)
        {
            _message.Text = "Cancelled.";
            return;
        }

        ConnectingOutcome outcome = ConnectingDialog.Run(_app, name, token => _tester.TestAsync(spec, token));
        if (outcome.Result is { } result)
        {
            _message.Text = ConnectingDialog.Describe(result);
        }
        else if (outcome.IsCancelled)
        {
            _message.Text = "Cancelled.";
        }
        else
        {
            ShowError(outcome.Error!);
        }
    }

    // OK: the draft is computed, a new plain-text password is confirmed, and the configuration editor saves the connection. A problem stays in the dialog.
    private void Save()
    {
        if (!ComputeDraft(out DraftResult draft, out ProviderInfo provider))
        {
            ShowError(draft.Error!);
            return;
        }

        string? nameError = ConnectionDraft.NameError(_name.Text);
        if (nameError is not null)
        {
            ShowError(nameError);
            return;
        }

        if (draft.NewPlainTextPassword
            && Confirm.Choose(
                _app,
                "Plain-text password",
                $"The password will be saved as plain text in {_config.Path}. Save it?",
                "Save",
                "Cancel") != 0)
        {
            return;
        }

        try
        {
            var editor = new DbxConfigEditor(_config.Path);
            DbxConfig saved = _existing is null
                ? editor.AddConnection(_name.Text, provider.InvariantName, draft.ConnectionString!)
                : editor.UpdateConnection(
                    _existing.Name,
                    _existing.Provider,
                    _existing.ConnectionString,
                    _name.Text,
                    provider.InvariantName,
                    draft.ConnectionString!);
            Result = new ConnectionEditResult(saved, _name.Text, draft.SessionPassword);
            _app.RequestStop(this);
        }
        catch (DbxException ex)
        {
            ShowError(ex.Message);
        }
    }

    // Takes a password out of the connection string field into the password field, when the text has one. The password is a secret reference when
    // it is one placeholder, which goes to the reference mode without its prefix and closing brace; otherwise it is a typed password. The mode is
    // set first, since a change of mode clears the password field.
    private void TakePassword()
    {
        ProviderInfo provider = KnownProviders.All[Math.Clamp(_provider.Index, 0, KnownProviders.All.Count - 1)];
        (string Text, string? Password, string? Keyword)? taken = ConnectionDraft.ExtractPassword(provider, _connection.Text);
        if (taken is not { } extracted)
        {
            return;
        }

        _connection.Text = extracted.Text;
        _message.Text = string.Empty;
        if (extracted.Password is not { } password)
        {
            return;
        }

        _passwordKeyword = extracted.Keyword;
        bool reference = AwsSecretPlaceholders.IsSinglePlaceholder(password);
        _mode.Value = reference ? 1 : 0;
        _password.Text = reference
            ? password.Substring(AwsSecretPlaceholders.Prefix.Length, password.Length - AwsSecretPlaceholders.Prefix.Length - 1)
            : password;
    }

    // The draft of the fields. Returns false, with the problem in the draft, when the connection string or the password is wrong.
    private bool ComputeDraft(out DraftResult draft, out ProviderInfo provider)
    {
        provider = KnownProviders.All[Math.Clamp(_provider.Index, 0, KnownProviders.All.Count - 1)];

        // A keyword taken with a password is forgotten when the provider no longer has it (the provider was changed after the paste).
        if (_passwordKeyword is not null && !provider.PasswordKeywords.Contains(_passwordKeyword, StringComparer.OrdinalIgnoreCase))
        {
            _passwordKeyword = null;
        }

        draft = ConnectionDraft.Compute(
            provider,
            _existing?.ConnectionString,
            _connection.Text,
            _mode.Value == 1 ? PasswordMode.SecretReference : PasswordMode.Password,
            _password.Text,
            _passwordKeyword,
            savePassword: _savePassword.Value == CheckState.Checked);
        return draft.Error is null;
    }

    private void ShowError(string message)
    {
        _message.Text = message;
    }

    // The provider names for the choice: the display names, in the order of the known providers.
    private static List<string> ProviderLabels() => KnownProviders.All.Select(provider => provider.DisplayName).ToList();

    private static Label Caption(string text, int row) => LiteralLabel.Literal(new Label { X = 0, Y = row, Text = text });

    private TextField Field(int row, string text) => new() { X = FieldX, Y = row, Width = Dim.Fill(), Text = text };

    // A row of choices: the arrow keys change the value. The selector is one Tab stop: Tab moves past its options instead of through each.
    private OptionSelector Choice(int row, IReadOnlyList<string> labels, int value)
    {
        var choice = new OptionSelector
        {
            X = FieldX,
            Y = row,
            Orientation = Terminal.Gui.ViewBase.Orientation.Horizontal,
            TabBehavior = Terminal.Gui.ViewBase.TabBehavior.NoStop,
            Labels = labels.ToList(),
            Value = value,
        };
        return choice;
    }
}
