using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>Path completion stays in the pane and never takes focus from the field.</summary>
internal sealed class PathListAutocomplete : AppendAutocomplete
{
    private readonly TextField _field;
    private readonly BrowserPane _pane;
    private readonly PathCompletion _generator;
    private string? _prefix;
    private int _first;
    private object? _retry;
    internal CompletionPopup Popup { get; } = new() { ShowTopBorder = false };

    internal PathListAutocomplete(TextField field, BrowserPane pane, FolderNameCache names) : base(field)
    {
        _field = field;
        _pane = pane;
        _generator = new PathCompletion(() => pane.Folder, names);
        SuggestionGenerator = _generator;
        pane.Disposing += (_, _) => ClearSuggestions();
        Popup.ItemClicked += index => Accept(_first + index);
        Popup.Scrolled += Move;
        pane.ViewportChanged += (_, _) => Layout();
    }

    // The popup is a sibling of the field. There is no inline suffix to draw.
    public override void RenderOverlay(System.Drawing.Point renderAt) { }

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

    public override void ClearSuggestions()
    {
        if (_retry != null) _field.App?.RemoveTimeout(_retry);
        _retry = null;
        _prefix = null;
        _first = 0;
        SelectedIdx = Popup.Selected = -1;
        Popup.Visible = false;
        Popup.Rows = [];
        base.ClearSuggestions();
    }

    public override bool ProcessKey(Key key)
    {
        if (key == Key.Enter)
        {
            // Let the browser open the resulting path on this same key press.
            if (SelectedIdx >= 0) Accept(SelectedIdx, submit: true);
            return false;
        }
        if (key == Key.Esc && Popup.Visible) ClearSuggestions();
        else if (key == Key.Tab) Accept(Math.Max(0, SelectedIdx));
        else if (key == Key.CursorDown) Move(1);
        else if (key == Key.CursorUp) Move(-1);
        else if (key == Key.PageUp) Move(-Math.Max(1, Popup.Rows.Length));
        else if (key == Key.PageDown) Move(Math.Max(1, Popup.Rows.Length));
        else return false;
        return true;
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
        int count = Math.Min(Math.Min(8, Suggestions.Count), _pane.Viewport.Height - 3);
        if (count < 1 || _pane.Viewport.Width < 4 || !_field.HasFocus)
        {
            Popup.Visible = false;
            return;
        }

        if (SelectedIdx >= 0) _first = Math.Clamp(_first, SelectedIdx - count + 1, SelectedIdx);
        _first = Math.Clamp(_first, 0, Suggestions.Count - count);
        var rows = Suggestions.Skip(_first).Take(count).Select(s => new CompletionRow(s.Replacement)).ToArray();
        int width = Math.Min(_pane.Viewport.Width, Math.Max(24, rows.Max(row => TextWidth.Columns(row.Text)) + 2));
        int start = TextWidth.Columns(_field.Text[..^Suggestions[0].Remove]);
        int x = Math.Clamp(start - 1, 0, _pane.Viewport.Width - width);
        Popup.Frame = new(x, 2, width, count + 1);
        Popup.Rows = rows;
        Popup.Selected = SelectedIdx - _first;
        Popup.Previous = _first > 0;
        Popup.More = _first + count < Suggestions.Count;
        Popup.Visible = true;
        Popup.SetNeedsDraw();
    }
}
