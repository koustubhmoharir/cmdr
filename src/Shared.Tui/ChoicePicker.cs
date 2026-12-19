using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// A popup of values for picking one, shown below an anchor view or above it when there is more room there, inside a host view that
/// draws it over the other subviews. Two modes, made by the factories. <see cref="ForField"/> is for a text field: its text filters the
/// values, the popup opens as the text is typed and shows the matches, and accepting a value puts it into the field. <see cref="ForList"/>
/// shows all the values with the current one highlighted, opened by Down or by a click on the anchor, and accepting a value only raises
/// <see cref="Accepted"/>. In both, Down opens the popup while it is closed; while it is open Up and Down move the highlight, Enter and Tab
/// accept it, and Esc closes it. A click on a row accepts that row. The anchor losing the focus closes the popup. The popup shows up to
/// <see cref="MaxRows"/> values and scrolls to the highlighted one. In suggest mode (see <see cref="ForField"/>) the popup opens with no
/// row highlighted, and Enter and Tab then close it without accepting anything. UI thread only.
/// </summary>
public sealed class ChoicePicker
{
    /// <summary>The most rows the popup shows at once. A longer list scrolls to the highlighted value.</summary>
    public const int MaxRows = 8;

    /// <summary>
    /// The scheme of the popup: the values in light gray on a dark blue-gray, and the highlighted value white on the focus blue of the
    /// dialogs, so the highlight shows although the popup never has the focus. Built once.
    /// </summary>
    private static readonly Scheme PopupScheme = new()
    {
        Normal = new Attribute(new Color(0xD0, 0xD0, 0xD0), new Color(0x2A, 0x33, 0x40)),
        HotNormal = new Attribute(new Color(0xD0, 0xD0, 0xD0), new Color(0x2A, 0x33, 0x40)),
        Active = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78)),
        Focus = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78)),
        HotFocus = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78)),
        Highlight = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78)),
    };

    private readonly View _host;
    private readonly View _anchor;
    private readonly IReadOnlyList<string> _values;

    // The field of a text-mode picker, whose text filters the values; null in list mode.
    private readonly TextField? _field;

    // The index of the value highlighted when a list-mode picker opens; null in text mode.
    private readonly Func<int>? _current;

    // True in suggest mode: the popup opens with no row highlighted, and Enter and Tab with none highlighted are not taken.
    private readonly bool _suggest;

    // The popup of the values. It never has the focus: the anchor keeps it, and its keys come to the picker through the anchor.
    private readonly ListView _popup;

    // The values the popup shows now, and the index in the full list of each, in the order shown.
    private IReadOnlyList<string> _shown = Array.Empty<string>();
    private IReadOnlyList<int> _shownPositions = Array.Empty<int>();

    // True while a value is put into the field by the popup, so that the change does not reopen the popup.
    private bool _accepting;

    private ChoicePicker(View host, View anchor, IReadOnlyList<string> values, TextField? field, Func<int>? current, bool suggest)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(values);
        _host = host;
        _anchor = anchor;
        _values = values;
        _field = field;
        _current = current;
        _suggest = suggest;

        // Added last to the host, so that it is drawn over the other subviews the host has.
        _popup = new PopupList(this) { X = 0, Y = 0, Width = 1, Height = 1, CanFocus = false, Visible = false, MousePositionTracking = true };
        _popup.SetScheme(PopupScheme);

        // A click on a row activates it (the list selects the row first), and accepts it, as Enter does.
        _popup.Activated += (_, e) =>
        {
            if (e.Value?.Binding is MouseBinding && IsOpen)
            {
                AcceptHighlighted();
            }
        };
        host.Add(_popup);

        // Handled before the anchor's own bindings: a key the popup takes is not typed, and Enter or Tab is not the anchor's own action.
        anchor.KeyDown += (_, key) =>
        {
            if (key is not null && HandleKey(key))
            {
                key.Handled = true;
            }
        };
        anchor.HasFocusChanged += (_, _) =>
        {
            if (!anchor.HasFocus)
            {
                Close();
            }
        };
    }

    private sealed class PopupList(ChoicePicker owner) : ListView
    {
        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.Flags == MouseFlags.PositionReport)
            {
                if (owner.IsOpen && mouse.Position is { } position
                    && position.X >= 0 && position.X < Viewport.Width && position.Y >= 0 && position.Y < Viewport.Height)
                {
                    int row = Viewport.Y + position.Y;
                    if (row >= 0 && row < owner._shown.Count)
                    {
                        SelectedItem = row;
                    }
                }

                return true;
            }

            return base.OnMouseEvent(mouse);
        }
    }

    /// <summary>The values the popup shows now, in order: empty when it is closed.</summary>
    public IReadOnlyList<string> Shown => IsOpen ? _shown : Array.Empty<string>();

    /// <summary>The highlighted value of the popup, or null when it is closed.</summary>
    public string? Highlighted => HighlightedRow is int row ? _shown[row] : null;

    /// <summary>True while the popup is shown.</summary>
    public bool IsOpen => _popup.Visible;

    /// <summary>
    /// Raised after a value is accepted and the popup is closed, with the index of the value in the full list the picker was made with
    /// (not in <see cref="Shown"/>).
    /// </summary>
    public event Action<int>? Accepted;

    /// <summary>
    /// Makes a text field's popup: the values that contain the field's text, ignoring case, are shown as the text is typed, and closed when
    /// nothing matches. Accepting a value puts it into the field, with the cursor at its end.
    /// </summary>
    /// <remarks>
    /// In search mode (<paramref name="suggest"/> false) the first match is highlighted as the text is typed, so Enter takes it. In suggest
    /// mode the values are only suggestions: no row is highlighted until Down (the first) or Up (the last) is pressed, and Enter or Tab with
    /// no row highlighted closes the popup and is not taken, so the field keeps the text typed and the key does its usual work.
    /// </remarks>
    /// <param name="host">The view the popup is added to, drawn over its other subviews. Its viewport is the room the popup has.</param>
    /// <param name="field">The text field the values are picked for. Its keys and focus drive the popup.</param>
    /// <param name="values">The values to pick from, in the order they are shown.</param>
    /// <param name="suggest">True for suggest mode (see the remarks); false, the default, for search mode.</param>
    public static ChoicePicker ForField(View host, TextField field, IReadOnlyList<string> values, bool suggest = false)
    {
        ArgumentNullException.ThrowIfNull(field);
        var picker = new ChoicePicker(host, field, values, field, null, suggest);
        field.TextChanged += (_, _) =>
        {
            if (!picker._accepting)
            {
                picker.Open();
            }
        };
        return picker;
    }

    /// <summary>
    /// Makes a popup of all the values, with the value <paramref name="current"/> returns highlighted when it opens. Opened by Down while it
    /// is closed, or by a click on the anchor, and a second click on the anchor closes it. Accepting a value only raises <see cref="Accepted"/>:
    /// the anchor's text is not changed.
    /// </summary>
    /// <remarks>
    /// The click reaches the picker through the anchor's <see cref="View.MouseEvent"/>, which a view does not get when its own
    /// <c>OnMouseEvent</c> takes the click first: a <see cref="TextField"/> does, so a text field cannot be the anchor of a list-mode
    /// picker that is opened by a click.
    /// </remarks>
    /// <param name="host">The view the popup is added to, drawn over its other subviews. Its viewport is the room the popup has.</param>
    /// <param name="anchor">The view the popup is shown below or above. Its keys and clicks drive the popup.</param>
    /// <param name="values">The values to pick from, in the order they are shown.</param>
    /// <param name="current">The index of the value to highlight when the popup opens. One out of the range of the values highlights the first.</param>
    public static ChoicePicker ForList(View host, View anchor, IReadOnlyList<string> values, Func<int> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var picker = new ChoicePicker(host, anchor, values, null, current, suggest: false);

        // The click only, not the release before it: the terminal sends both, and the popup would open and close at once.
        anchor.MouseEvent += (_, mouse) =>
        {
            if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
            {
                return;
            }

            if (picker.IsOpen)
            {
                picker.Close();
            }
            else
            {
                picker.Open();
            }

            mouse.Handled = true;
        };
        return picker;
    }

    /// <summary>
    /// Opens the popup with the values that match the field's text (all of them in list mode), or refreshes it when it is open, with the
    /// first match highlighted (in list mode, the one the current index names; in suggest mode, none). Closes it when nothing matches. True
    /// when the popup is open afterwards.
    /// </summary>
    public bool Open()
    {
        IReadOnlyList<int> positions = _field is null
            ? Enumerable.Range(0, _values.Count).ToList()
            : ChoiceListSource.MatchingPositions(_values, _field.Text ?? string.Empty);
        if (positions.Count == 0)
        {
            Close();
            return false;
        }

        string text = _field?.Text ?? string.Empty;
        _shownPositions = positions;
        _shown = positions.Select(position => _values[position]).ToList();
        _popup.Source = new ChoiceListSource(_shown, text);
        _popup.SelectedItem = _field is null ? InitialRow(positions.Count) : InitialFieldRow();
        PlacePopup(_shown.Count);
        _popup.Visible = true;
        _popup.SetNeedsDraw();
        return true;
    }

    /// <summary>Whether a screen position is inside the open popup.</summary>
    public bool ContainsScreenPosition(System.Drawing.Point position) => IsOpen && _popup.FrameToScreen().Contains(position);

    /// <summary>Closes the popup, if it is open, without accepting anything.</summary>
    public void Close()
    {
        _popup.Visible = false;
        _shown = Array.Empty<string>();
        _shownPositions = Array.Empty<int>();
    }

    // The row a list-mode popup highlights when it opens: the current value's, or the first when that is out of the range.
    private int InitialRow(int count)
    {
        int current = _current!();
        return current >= 0 && current < count ? current : 0;
    }

    // The row a text-field popup highlights when it opens: the first match in search mode, none in suggest mode.
    private int? InitialFieldRow() => _suggest ? null : 0;

    // The row of the highlighted value in the popup, or null when the popup is closed.
    private int? HighlightedRow => IsOpen && _popup.SelectedItem is int row && row >= 0 && row < _shown.Count ? row : null;

    /// <summary>
    /// The keys of the picker. Returns true when the key is taken: Down opens the popup, and with the popup open Up and Down move, Enter
    /// and Tab accept, Esc closes it. In suggest mode with no row highlighted, Down highlights the first row and Up the last, and Enter and
    /// Tab close the popup without being taken.
    /// </summary>
    private bool HandleKey(Key key)
    {
        if (!IsOpen)
        {
            if (key != Key.CursorDown || !Open())
            {
                return false;
            }

            // Down asks for the list, so its first value is highlighted even in suggest mode.
            if (_suggest)
            {
                _popup.SelectedItem = 0;
            }

            return true;
        }

        if (key == Key.CursorDown)
        {
            if (_suggest && HighlightedRow is null)
            {
                _popup.SelectedItem = 0;
                return true;
            }

            _popup.MoveDown();
            return true;
        }

        if (key == Key.CursorUp)
        {
            if (_suggest && HighlightedRow is null)
            {
                _popup.SelectedItem = _shown.Count - 1;
                return true;
            }

            _popup.MoveUp();
            return true;
        }

        if (key == Key.Enter || key == Key.Tab)
        {
            if (_suggest && HighlightedRow is null)
            {
                Close();
                return false;
            }

            AcceptHighlighted();
            return true;
        }

        if (key == Key.Esc)
        {
            Close();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Puts the popup under the anchor's row over the anchor's width, or above the row when there is more room there. Its rows are the
    /// visible rows of the host, so it never covers what is below the host's viewport. The height is the count up to
    /// <see cref="MaxRows"/>, cut to the room on that side. It is laid out at once, so that the list scrolls to the highlight.
    /// </summary>
    private void PlacePopup(int count)
    {
        // The anchor's position in the host's viewport, from the screen: the host's viewport may be scrolled, and the anchor may be inside a
        // scrolled view, so the screen is the one place where both are right.
        System.Drawing.Rectangle hostScreen = _host.ViewportToScreen();
        System.Drawing.Rectangle anchorScreen = _anchor.FrameToScreen();
        int row = anchorScreen.Y - hostScreen.Y;
        int x = anchorScreen.X - hostScreen.X;

        int roomBelow = _host.Viewport.Height - (row + 1);
        int roomAbove = row;
        int wanted = Math.Min(count, MaxRows);

        bool below = roomBelow >= wanted || roomBelow >= roomAbove;
        int height = Math.Max(1, below ? Math.Min(wanted, roomBelow) : Math.Min(wanted, roomAbove));
        int top = below ? row + 1 : Math.Max(0, row - height);

        // X and Y are in the host's content, which is offset from its viewport when the host is scrolled.
        _popup.X = x + _host.Viewport.X;
        _popup.Y = top + _host.Viewport.Y;
        _popup.Width = anchorScreen.Width;
        _popup.Height = height;
        _popup.Layout();
    }

    /// <summary>
    /// Puts the highlighted value into the field, when there is one, and closes the popup. The field keeps the focus, and its cursor goes
    /// to the end of the value, which is scrolled into view. Then raises <see cref="Accepted"/> with the value's index in the full list.
    /// </summary>
    private void AcceptHighlighted()
    {
        int? row = HighlightedRow;
        int? position = row is int highlighted ? _shownPositions[highlighted] : null;
        string? value = Highlighted;
        Close();
        if (position is not int accepted || value is null)
        {
            return;
        }

        if (_field is not null)
        {
            _accepting = true;
            try
            {
                _field.Text = value;
            }
            finally
            {
                _accepting = false;
            }

            // MoveEnd, unlike setting InsertionPoint, scrolls the field so that the cursor is visible.
            _field.MoveEnd();
        }

        Accepted?.Invoke(accepted);
    }
}
