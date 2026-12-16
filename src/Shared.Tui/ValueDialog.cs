using Terminal.Gui.App;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The value viewer: the full text of a cell or of a message in a read-only text box, with its line breaks, and no word wrap. Esc closes it;
/// Ctrl+C copies all of the text through <paramref name="copy"/>. The text is not edited; it is highlighted when a highlighting definition is given
/// (dbx's SQL values). Shared by dbx and csvedit.
/// </summary>
public sealed class ValueDialog : Dialog<bool>, IScopedDialog
{
    private readonly string _text;
    private readonly Action<string> _copy;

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

        var area = new TextArea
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
            area.HighlightingDefinition = highlighting;
        }

        // Ctrl+C is the viewer's own copy of all the text, not the editor's copy of a selection.
        area.KeyBindings.Remove(Key.C.WithCtrl);
        Add(area);

        var hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        hints.Show("Esc Close  ^C Copy", message: false);
        Add(hints);
        TabRing.Attach(this);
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
