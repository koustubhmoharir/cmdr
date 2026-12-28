using Terminal.Gui.App;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The value viewer: the full text of a cell or of a message in a read-only text box, with its line breaks, and no word wrap. Esc closes it;
/// Ctrl+C copies all of the text through <paramref name="copy"/>. The text is not edited; it is highlighted when a highlighting definition is given
/// (dbx's SQL values). Shared by dbx and csvedit. It can have one more button beside its hints (see <see cref="AddAction"/>).
/// </summary>
public sealed class ValueDialog : Dialog<bool>, IScopedDialog
{
    private const string Hints = "Esc Close  ^C Copy";

    private readonly TextArea _area;
    private readonly HintsLine _hints;
    private readonly Action<string> _copy;
    private string _text;
    private Button? _action;

    /// <summary>Creates the viewer. It is shown when it is run.</summary>
    /// <param name="app">The running application: the viewer is sized to its screen.</param>
    /// <param name="title">The title, such as the column name.</param>
    /// <param name="text">The full text to show.</param>
    /// <param name="copy">Receives the text when Ctrl+C is pressed.</param>
    /// <param name="highlighting">
    /// The syntax highlighting of the text, such as the SQL of a query's value, or null for none. The text stays read-only and is drawn as the
    /// editor draws any highlighted text.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="highlighting"/> is <c>null</c>.</exception>
    public ValueDialog(IApplication app, string title, string text, Action<string> copy, IHighlightingDefinition? highlighting = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(copy);
        _text = text;
        _copy = copy;

        Title = title;
        // Sized to the screen when it is run, and to its tab when it is hosted in one (see DialogScope).
        Width = Dim.Func(_ => Math.Max(1, (SuperView?.Viewport.Width ?? app.Screen.Width) - 4));
        Height = Dim.Func(_ => Math.Max(1, (SuperView?.Viewport.Height ?? app.Screen.Height) - 2));

        _area = new TextArea
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            WordWrap = false,
            ReadOnly = true,
            Text = text,
        };
        if (highlighting is not null)
        {
            _area.HighlightingDefinition = highlighting;
        }

        // Ctrl+C is the viewer's own copy of all the text, not the editor's copy of a selection.
        _area.KeyBindings.Remove(Key.C.WithCtrl);
        Add(_area);

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.Show(Hints, message: false);
        Add(_hints);
        TabRing.Attach(this);
    }

    /// <summary>
    /// Adds a button at the right of the hints. It does not close the dialog. A disabled one only shows that there is such an
    /// action, and a <see cref="Note"/> can say why.
    /// </summary>
    public void AddAction(string title, bool enabled, Action clicked)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(clicked);
        if (_action is not null)
        {
            throw new InvalidOperationException("The dialog has its button already.");
        }

        _action = new Button { Text = title, X = Pos.AnchorEnd(), Y = Pos.AnchorEnd(1), Enabled = enabled };
        _action.Accepting += (_, args) =>
        {
            args.Handled = true;
            clicked();
        };
        Add(_action);
        // The button is its title in brackets with a space on each side.
        _hints.Width = Dim.Fill(title.Length + 5);
    }

    /// <summary>Removes the button of <see cref="AddAction"/>.</summary>
    public void RemoveAction()
    {
        if (_action is null)
        {
            return;
        }

        bool focused = _action.HasFocus;
        Remove(_action);
        _action.Dispose();
        _action = null;
        _hints.Width = Dim.Fill();
        if (focused)
        {
            _area.SetFocus();
        }
    }

    /// <summary>A short note after the hints, or empty for none.</summary>
    public string Note
    {
        set => _hints.Show(string.IsNullOrEmpty(value) ? Hints : $"{Hints}  {value}", message: false);
    }

    /// <summary>Says something in place of the hints, such as why the button failed.</summary>
    public void Say(string message) => _hints.Show(message, message: true);

    /// <summary>Shows another text in place of the one shown, which is then also what is copied.</summary>
    public void Replace(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
        _area.Text = text;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.C.WithCtrl)
        {
            _copy(_text);
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }
}
