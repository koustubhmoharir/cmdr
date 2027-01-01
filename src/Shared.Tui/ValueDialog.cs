using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Editor.Rendering;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The value viewer: the full text of a cell or of a message in a read-only text box, with its line breaks, and no word wrap. Esc closes it;
/// Ctrl+C copies all of the text through <paramref name="copy"/>. The text is not edited. It is highlighted when a highlighting definition is
/// given (dbx's SQL values), or drawn in the tones of its spans (see <see cref="StyledText"/>). Shared by dbx and csvedit. It can have one more
/// button beside its hints (see <see cref="AddAction"/>).
/// </summary>
/// <remarks>
/// The viewer is as large as its content: the longest line, the title and the hints (with the message and the button) set its width, and its
/// lines set its height, up to the screen (its width is at most the screen less four columns, its height the screen less two). Longer text
/// scrolls. It grows when the text, the message or the button grows, and it does not shrink while it is open.
/// </remarks>
public sealed class ValueDialog : Dialog<bool>, IScopedDialog
{
    private const string Hints = "Esc Close  ^C Copy";

    // The smallest width of a viewer that the screen allows, and the columns a border and a spare column take beside its content.
    private const int MinimumWidth = 40;
    private const int BorderAndSpare = 3;

    // The columns a tab can take beside the one it is counted as: the box indents by four.
    private const int TabExtra = 3;

    // The rows the text does not use: the blank row under the text, the hints row and the two borders.
    private const int FrameRows = 4;

    // The width a button takes beside the hints: its title in brackets with a space on each side, and a gap.
    private const int ActionGap = 5;

    private readonly IApplication _app;
    private readonly TextArea _area;
    private readonly HintsLine _hints;
    private readonly Action<string> _copy;
    private readonly SpanPainter _painter;
    private StyledText _styled;
    private Button? _action;
    private int _actionWidth;
    private string _hintText = Hints;

    // The width of the text area when it last changed (see the constructor).
    private int _areaWidth = -1;

    // The extent of the text shown, computed once per text: its longest line in columns, and its number of lines.
    private int _textColumns;
    private int _textLines;
    private int _titleColumns;

    // The content size the viewer needs. It only grows while the viewer is open.
    private int _width;
    private int _height;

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
        : this(app, title, StyledText.Plain(text), copy, highlighting)
    {
    }

    /// <summary>Creates the viewer for a styled text. It is shown when it is run.</summary>
    /// <param name="app">The running application: the viewer is sized to its screen.</param>
    /// <param name="title">The title, such as the column name.</param>
    /// <param name="text">The text to show, with its spans drawn in their tones.</param>
    /// <param name="copy">Receives the plain text when Ctrl+C is pressed.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public ValueDialog(IApplication app, string title, StyledText text, Action<string> copy)
        : this(app, title, text, copy, highlighting: null)
    {
    }

    private ValueDialog(IApplication app, string title, StyledText text, Action<string> copy, IHighlightingDefinition? highlighting)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(copy);
        _app = app;
        _styled = text;
        _copy = copy;

        Title = title;
        _titleColumns = TextWidth.Columns(title);
        (_textColumns, _textLines) = Extent(text.Text);

        // Sized to the screen when it is run, and to its tab when it is hosted in one (see DialogScope). The content size sets it within that.
        Width = Dim.Func(_ => Math.Min(Math.Max(1, Available(vertical: false) - 4), Math.Max(MinimumWidth, _width)));
        Height = Dim.Func(_ => Math.Min(Math.Max(1, Available(vertical: true) - 2), _height));

        _painter = new SpanPainter(() => app.Driver?.DefaultAttribute) { Text = text };
        _area = new TextArea
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            WordWrap = false,
            ReadOnly = true,
            Text = text.Text,
        };
        if (highlighting is not null)
        {
            _area.HighlightingDefinition = highlighting;
        }

        // The spans are drawn by a transformer, which the editor runs for every line it draws (so it does not cache them).
        _area.LineTransformers.Add(_painter);

        // Ctrl+C is the viewer's own copy of all the text, not the editor's copy of a selection.
        _area.KeyBindings.Remove(Key.C.WithCtrl);
        Add(_area);
        // The editor lays out its text when the text is set, at the width it has then, and cuts it there when the viewer grows after that. So the text
        // is set again when the box gets wider. (Switching the word wrap would do it too, but it takes very long on a long line.)
        _area.ViewportChanged += (_, _) =>
        {
            int width = _area.Viewport.Width;
            bool wider = width > _areaWidth;
            _areaWidth = width;
            if (!wider)
            {
                return;
            }

            int caret = _area.CaretOffset;
            (int left, int top) = _area.SavedViewport;
            _area.Text = _styled.Text;
            _area.CaretOffset = caret;
            _area.RestoreViewport(left, top);
        };

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        ShowHints(Hints, message: false);
        Add(_hints);
        TabRing.Attach(this);
        Grow();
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
        _actionWidth = title.Length + ActionGap;
        _hints.Width = Dim.Fill(_actionWidth);
        Grow();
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
        _actionWidth = 0;
        _hints.Width = Dim.Fill();
        if (focused)
        {
            _area.SetFocus();
        }
    }

    /// <summary>A short note after the hints, or empty for none.</summary>
    public string Note
    {
        set
        {
            ShowHints(string.IsNullOrEmpty(value) ? Hints : $"{Hints}  {value}", message: false);
            Grow();
        }
    }

    /// <summary>Says something in place of the hints, such as why the button failed.</summary>
    public void Say(string message)
    {
        ShowHints(message, message: true);
        Grow();
    }

    /// <summary>Shows another text in place of the one shown, which is then also what is copied.</summary>
    public void Replace(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Replace(StyledText.Plain(text));
    }

    /// <summary>
    /// Shows another styled text in place of the one shown, with its spans. The plain text of it is what is copied. The viewer grows to fit it, but
    /// does not shrink.
    /// </summary>
    public void Replace(StyledText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _styled = text;
        (_textColumns, _textLines) = Extent(text.Text);
        _painter.Text = text;
        _area.Text = text.Text;
        _area.SetNeedsDraw();
        Grow();
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.C.WithCtrl)
        {
            _copy(_styled.Text);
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

    // The columns or rows the screen, or the tab the viewer is hosted in, gives the viewer.
    private int Available(bool vertical) => vertical
        ? SuperView?.Viewport.Height ?? _app.Screen.Height
        : SuperView?.Viewport.Width ?? _app.Screen.Width;

    // The longest line in columns, and the number of lines, of a text. Its line ends are the line feeds; a carriage return is not a
    // column, and a tab counts as the most it can take.
    private static (int Columns, int Lines) Extent(string text)
    {
        int columns = 0;
        int lines = 0;
        foreach (string line in text.Split('\n'))
        {
            columns = Math.Max(columns, TextWidth.Columns(line.TrimEnd('\r')) + (TabExtra * line.Count(ch => ch == '\t')));
            lines++;
        }

        return (columns, lines);
    }

    // Shows the hints, or a message in their place, and remembers the text for the width.
    private void ShowHints(string text, bool message)
    {
        _hintText = text;
        _hints.Show(text, message);
    }

    // Takes the size the content needs: the longest of the text, the title and the hints (with the button) and the lines of the text. It keeps
    // the largest size it had, so the viewer grows and does not shrink.
    private void Grow()
    {
        int hints = TextWidth.Columns(_hintText) + _actionWidth;
        _width = Math.Max(_width, Math.Max(Math.Max(_textColumns, _titleColumns), hints) + BorderAndSpare);
        _height = Math.Max(_height, _textLines + FrameRows);
        SetNeedsLayout();
        _area.SetNeedsLayout();
    }

    /// <summary>Paints the spans of a styled text: the foreground and the bold of each span change, and the background stays.</summary>
    private sealed class SpanPainter(Func<Attribute?> terminalDefaults) : IVisualLineTransformer
    {
        /// <summary>The text whose spans are painted.</summary>
        public StyledText Text { get; set; } = StyledText.Plain(string.Empty);

        /// <inheritdoc/>
        public void Transform(CellVisualLine line)
        {
            if (Text.Spans.Count == 0)
            {
                return;
            }

            foreach (CellVisualLineElement element in line.Elements)
            {
                if (element is not TextRunElement || Text.SpanAt(element.DocumentOffset) is not { } span)
                {
                    continue;
                }

                // A transparent background is the terminal's own, so the tone is picked on the terminal's background.
                Attribute current = element.Attribute;
                Color background = current.Background.A != 0 ? current.Background : terminalDefaults()?.Background ?? current.Background;
                TextStyle style = span.Tone.Bold ? current.Style | TextStyle.Bold : current.Style;
                element.Attribute = new Attribute(span.Tone.On(background), current.Background, style);
            }
        }
    }
}
