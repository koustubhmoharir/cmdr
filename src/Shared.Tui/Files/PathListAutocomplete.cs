using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Files;

/// <summary>Where a path field with completion is, which decides what it suggests and what Enter does.</summary>
public enum PathCompletionMode
{
    /// <summary>A path row that goes to what is typed: files and folders, and Enter on a suggestion takes it and goes on.</summary>
    Locator,

    /// <summary>A field of a dialog that names a folder: folders only, and Enter takes the suggestion and no more.</summary>
    Dialog,
}

/// <summary>Path suggestions share the field’s container and leave keyboard focus in the field.</summary>
public sealed class PathListAutocomplete : AppendAutocomplete
{
    private readonly TextField _field;
    private readonly View _container;
    private readonly PathCompletionMode _mode;
    private readonly InputBorder _border;
    private readonly PathCompletion _generator;
    private string? _prefix;
    private int _first;
    private object? _retry;
    /// <summary>The list of suggestions, below the field.</summary>
    public CompletionPopup Popup { get; } = new();

    /// <summary>Completes the path typed in a field. The owner sets it as the field's autocomplete and calls <see cref="AddPopup"/>.</summary>
    /// <param name="field">The field that the path is typed in.</param>
    /// <param name="container">The view that holds the field, which the popup is added to.</param>
    /// <param name="folder">Gives the folder that relative text is resolved against.</param>
    /// <param name="names">Reads the names of the folders.</param>
    /// <param name="mode">Where the field is.</param>
    /// <param name="pins">Gives the pinned paths, which a text with no separator suggests (see <see cref="PathCompletion"/>); null suggests names only.</param>
    public PathListAutocomplete(
        TextField field,
        View container,
        Func<string> folder,
        FolderNameCache names,
        PathCompletionMode mode,
        Func<IEnumerable<PinnedPath>>? pins = null) : base(field)
    {
        _field = field;
        _container = container;
        _mode = mode;
        _generator = new PathCompletion(folder, names, mode == PathCompletionMode.Dialog, pins);
        SuggestionGenerator = _generator;
        _border = new InputBorder(field) { Visible = false };
        container.Disposing += (_, _) => ClearSuggestions();
        Popup.ItemClicked += index => Accept(_first + index);
        Popup.Scrolled += Move;
        field.HasFocusChanged += (_, e) => { if (!e.NewValue) ClearSuggestions(); };
        field.KeyDown += OnFieldKeyDown;
        container.ViewportChanged += (_, _) => Layout();
        field.ViewportChanged += (_, _) => Layout();
    }

    /// <summary>Adds the popup to the container. Call it after the container's other views are added, so that it draws over them.</summary>
    public void AddPopup()
    {
        _container.Add(Popup);
        _container.Add(_border);
    }

    // The popup is a sibling of the field. There is no inline suffix to draw.
    /// <inheritdoc/>
    public override void RenderOverlay(System.Drawing.Point renderAt) { }

    /// <inheritdoc/>
    public override void GenerateSuggestions(AutocompleteContext context)
    {
        if (!_field.HasFocus || _field.SelectedLength > 0 || context.CursorPosition != context.CurrentLine.Count)
        {
            ClearSuggestions();
            return;
        }
        if (_prefix == _field.Text) return;
        ClearSuggestions();
        _prefix = _field.Text;
        base.GenerateSuggestions(context);
        SelectedIdx = -1;
        Layout();

        // Slow network folders can finish after the last keystroke. Retry only
        // the current prefix, without blocking the UI or stealing focus.
        if (_generator.Pending is { } pending && _field.App is { } app)
        {
            _retry = app.AddTimeout(TimeSpan.FromMilliseconds(40), () =>
            {
                if (!pending.IsCompleted) return true;
                _retry = null;
                _prefix = null;
                GenerateSuggestions(context);
                return false;
            });
        }
    }

    /// <inheritdoc/>
    public override void ClearSuggestions()
    {
        if (_retry != null) _field.App?.RemoveTimeout(_retry);
        _retry = null;
        _prefix = null;
        _first = 0;
        SelectedIdx = Popup.Selected = -1;
        Popup.Visible = false;
        _border.Visible = false;
        Popup.Rows = [];
        base.ClearSuggestions();
    }

    /// <inheritdoc/>
    public override bool ProcessKey(Key key)
    {
        if (key == Key.Enter || (_mode == PathCompletionMode.Locator && key == Key.Tab.WithShift))
        {
            if (_mode == PathCompletionMode.Dialog && Popup.Visible)
            {
                if (SelectedIdx >= 0) Accept(SelectedIdx);
                else ClearSuggestions();
                return true;
            }
            if (Popup.Visible && SelectedIdx >= 0) Accept(SelectedIdx, submit: true);
            return false;
        }
        if (!Popup.Visible) return false;
        if (key == Key.Esc) ClearSuggestions();
        else if (key == Key.Tab) Accept(Math.Max(0, SelectedIdx));
        else if (key == Key.CursorDown) Move(1);
        else if (key == Key.CursorUp) Move(-1);
        else if (key == Key.PageUp) Move(-Math.Max(1, Popup.Rows.Length));
        else if (key == Key.PageDown) Move(Math.Max(1, Popup.Rows.Length));
        else return false;
        return true;
    }

    // Down brings a closed list back, with no row highlighted. The field asks ProcessKey only while there are suggestions, so the key is taken from the
    // field's own event. It is handled when the list shows, or will once its folder is read; otherwise it goes on to the owner. An owner that subscribes
    // to the event after this one leaves a handled key alone.
    private void OnFieldKeyDown(object? sender, Key key)
    {
        if (key.Handled || key != Key.CursorDown || Popup.Visible) return;

        // The text may be the one that was suggested for last, which is not suggested for again until the suggestions are cleared.
        ClearSuggestions();
        List<Cell> line = Cell.ToCellList(_field.Text);
        Context = new AutocompleteContext(line, Math.Min(_field.InsertionPoint, line.Count), Context?.Canceled ?? false);
        GenerateSuggestions(Context);
        key.Handled = Popup.Visible || _retry is not null;
    }

    private void Move(int delta)
    {
        if (Suggestions.Count == 0) return;
        SelectedIdx = Math.Clamp(SelectedIdx + delta, 0, Suggestions.Count - 1);
        Layout();
    }

    private void Accept(int index, bool submit = false)
    {
        if (_field.Text != _prefix || !_field.HasFocus || index < 0 || index >= Suggestions.Count) return;
        var item = Suggestions[index];
        string path = _prefix[..^item.Remove] + item.Replacement;
        ClearSuggestions();
        // Enter opens the folder immediately, so skip listing its children.
        if (submit) _prefix = path;
        _field.Text = path;
        _field.MoveEnd();
    }

    private void Layout()
    {
        var origin = _field.Frame.Location;
        // Suggestions are generated before TextField updates Cursor; compute its
        // visible column from the current text, accounting for horizontal scrolling.
        int cursorX = origin.X + Math.Clamp(TextWidth.Columns(_field.Text) - _field.ScrollOffset, 0, Math.Max(0, _field.Viewport.Width - 1));
        int top = origin.Y + 1;
        int widthAvailable = _container.Viewport.Width;
        // Leave room for both borders and, in a dialog, the directory creation checkbox.
        int bottom = _container.Viewport.Height - (_mode == PathCompletionMode.Dialog ? 1 : 0);
        int count = Math.Min(Math.Min(8, Suggestions.Count), bottom - top - 2);
        if (count < 1 || widthAvailable < 4 || !_field.HasFocus)
        {
            Popup.Visible = false;
            _border.Visible = false;
            return;
        }
        if (SelectedIdx >= 0) _first = Math.Clamp(_first, SelectedIdx - count + 1, SelectedIdx);
        _first = Math.Clamp(_first, 0, Suggestions.Count - count);
        var shown = Suggestions.Skip(_first).Take(count).Select(s => s.Replacement).ToArray();
        int width = Math.Min(widthAvailable, Math.Max(24, shown.Max(TextWidth.Columns) + 2));
        Attribute normal = Popup.GetAttributeForRole(VisualRole.Normal);
        var rows = shown.Select(path => PathCompletionRow.Of(path, width - 2, normal, _field.App?.Driver?.DefaultAttribute)).ToArray();
        int start = origin.X + TextWidth.Columns(_field.Text[..^Suggestions[0].Remove]) - _field.ScrollOffset;
        int x = Math.Clamp(start - 1, 0, widthAvailable - width);
        bool partial = x + width - cursorX - 1 >= 2;
        Popup.ShowTopBorder = !partial;
        if (!partial) _border.Visible = false;
        Popup.Frame = new(x, top, width, count + (partial ? 1 : 2));
        Popup.Rows = rows;
        Popup.Selected = SelectedIdx - _first;
        Popup.Previous = _first > 0;
        Popup.More = _first + count < Suggestions.Count;
        Popup.Visible = true;
        Popup.SetNeedsDraw();
        if (partial)
        {
            int left = Math.Max(x, cursorX + 1);
            _border.Frame = new(left, origin.Y, x + width - left, 1);
            _border.Visible = true;
            _border.SetNeedsDraw();
        }
    }

    private sealed class InputBorder(TextField field) : View
    {
        protected override bool OnDrawingContent(DrawContext? context)
        {
            Move(0, 0);
            AddStr(new string('─', Math.Max(0, Viewport.Width - 1)) + "┐");
            return true;
        }

        protected override bool OnMouseEvent(Mouse mouse)
        {
            mouse.Position = field.ScreenToViewport(mouse.ScreenPosition);
            mouse.View = field;
            return field.NewMouseEvent(mouse) == true;
        }
    }
}
