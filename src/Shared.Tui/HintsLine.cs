using System.Text;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The bar on the window's last row: key hints, or a transient message in their place. The row is drawn on the view's normal colours, as the
/// rest of the window is. Each click target is drawn as a button on the target colours (<see cref="BarColors.TargetBackground"/> and
/// <see cref="BarColors.TargetText"/>), and the text outside the targets stays on the normal colours. A message is drawn bold, on the same
/// colours, and has no targets.
/// </summary>
/// <remarks>
/// <para>
/// <b>Layout.</b> The left text is cut at its right end to make room for the right part (see <see cref="Show(Hint, Hint)"/>), which stays
/// at the right edge. The left text keeps a gap of <see cref="RightPartLayout.Gap"/> columns before the right part, and the gap has no
/// click target. A line so narrow that no left text fits beside the gap shows the left text up to the right part, as it does without a
/// gap. A line narrower than the right part shows the start of it, at column zero, and no left text.
/// </para>
/// <para>
/// <b>Clicks.</b> A left click on a target performs its key, not the press: a key may open a menu, and the release and the click that follow the
/// press would then arrive outside the menu and close it. The press and the release on the line are handled, not passed on, and a quick second
/// click, which the fork reports as a double click, performs the key too. The key is raised through the application's keyboard (<see cref="Terminal.Gui.App.IKeyboard.RaiseKeyDownEvent(Terminal.Gui.Input.Key)"/>), as a key press from the
/// terminal is: the focused view takes it first, then the window. A click on text with no target, on a message, or past the text, does nothing.
/// </para>
/// <para>
/// <b>Focus.</b> The line cannot take the focus, so a press leaves the focused view and its selection as they are. The mapping of a press
/// is by display columns, measured with <see cref="TextWidth"/>, so a wide glyph such as <c>←</c> takes the columns it is drawn in.
/// </para>
/// <para>
/// <b>Search bars.</b> A followed <see cref="SearchBar"/> (see <see cref="Follow"/>) replaces the left hint with the search keys while its field has
/// the focus and no message is shown. The hint last shown is kept, and it comes back when the focus leaves the field.
/// </para>
/// </remarks>
public sealed class HintsLine : View
{
    private string _text = string.Empty;
    private string _right = string.Empty;
    private bool _message;
    private IReadOnlyList<HintTarget> _textTargets = [];
    private IReadOnlyList<HintTarget> _rightTargets = [];

    // The followed search bars, each with the handler that redraws the line when the bar's field changes.
    private readonly Dictionary<SearchBar, Action> _followed = [];

    /// <summary>Creates the line. It shows nothing until one of the <c>Show</c> methods is called.</summary>
    public HintsLine()
    {
        CanFocus = false;
    }

    /// <summary>The left hint shown now, with its click targets: the search keys while a followed bar's field has the focus (see <see cref="Follow"/>), otherwise the hint last shown.</summary>
    internal Hint Shown => EffectiveLeft();

    /// <summary>The right hint as last shown, with its click targets.</summary>
    internal Hint ShownRight => new(_right, _rightTargets);

    /// <summary>Shows the hint, replacing the one shown.</summary>
    /// <param name="hint">The hint.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hint"/> is <c>null</c>.</exception>
    public void Show(Hint hint)
    {
        ArgumentNullException.ThrowIfNull(hint);
        Set(hint.Text, message: false, string.Empty, hint.Targets, []);
    }

    /// <summary>
    /// Shows key hints: <paramref name="text"/> truncated at its right end to make room for <paramref name="right"/>, with a gap of
    /// <see cref="RightPartLayout.Gap"/> columns before it, and <paramref name="right"/> stays at the right edge. The targets of both are
    /// clickable.
    /// </summary>
    /// <param name="text">The left hint.</param>
    /// <param name="right">The right hint, such as the quit key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="right"/> is <c>null</c>.</exception>
    public void Show(Hint text, Hint right)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(right);
        Set(text.Text, message: false, right.Text, text.Targets, right.Targets);
    }

    /// <summary>
    /// Shows the text, with no click targets. A message is drawn bold. <paramref name="right"/> stays at the right edge; the text is
    /// truncated at its right end to make room for it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="message">Whether the text is a message, which is drawn bold.</param>
    /// <param name="right">Plain text that stays at the right edge.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="right"/> is <c>null</c>.</exception>
    public void Show(string text, bool message, string right = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(right);
        Set(text, message, right, [], []);
    }

    /// <summary>
    /// Follows a search bar: while its field has the focus and no message is shown, the left hint is the search keys (see
    /// <see cref="SearchHint"/>) in place of the hint last shown, which comes back when the focus leaves the field. The line redraws when the
    /// bar reports a change of its field. Following a bar that is followed already does nothing.
    /// </summary>
    /// <param name="bar">The search bar.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bar"/> is <c>null</c>.</exception>
    public void Follow(SearchBar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        if (_followed.ContainsKey(bar))
        {
            return;
        }

        Action redraw = () => SetNeedsDraw();
        _followed.Add(bar, redraw);
        bar.FieldStateChanged += redraw;
        SetNeedsDraw();
    }

    /// <summary>Stops following a search bar, so the line shows the hint last shown again. A bar that is not followed does nothing.</summary>
    /// <param name="bar">The search bar.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bar"/> is <c>null</c>.</exception>
    public void Unfollow(SearchBar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        if (!_followed.Remove(bar, out Action? redraw))
        {
            return;
        }

        bar.FieldStateChanged -= redraw;
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach ((SearchBar bar, Action redraw) in _followed)
            {
                bar.FieldStateChanged -= redraw;
            }

            _followed.Clear();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// The left hint drawn now: the search keys of the followed bar whose field has the focus, unless a message is shown, else the hint last shown.
    /// </summary>
    private Hint EffectiveLeft()
    {
        if (!_message && _followed.Keys.FirstOrDefault(bar => bar.HasFieldFocus) is { } bar)
        {
            return SearchHint.Build(bar.Query.Text.Length > 0);
        }

        return new Hint(_text, _textTargets);
    }

    private void Set(string text, bool message, string right, IReadOnlyList<HintTarget> textTargets, IReadOnlyList<HintTarget> rightTargets)
    {
        _text = text;
        _right = right;
        _message = message;
        _textTargets = textTargets;
        _rightTargets = rightTargets;
        SetNeedsDraw();
    }

    /// <summary>One grapheme as drawn: its text, its first column, its width in columns, and the key a click on it performs (null for none).</summary>
    private readonly record struct Cell(string Text, int Column, int Width, Key? Key, bool IsKeyText);

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        var bar = new Attribute(normal.Foreground, normal.Background, _message ? TextStyle.Bold : TextStyle.None);
        var button = new Attribute(BarColors.TargetText, BarColors.TargetBackground);
        var keyButton = new Attribute(BarColors.TargetKey, BarColors.TargetBackground);
        var bg = normal.Background.A == 0 ? App?.Driver?.DefaultAttribute?.Background ?? Color.None : normal.Background;
        var plainKey = bar with { Foreground = ColorContrast.Pick(BarColors.TargetKey, new Color(0x74, 0x43, 0x00), bg) };

        // The graphemes of a run share one attribute: a run is drawn as a button while its cells have a key.
        var run = new StringBuilder();
        Attribute? runAttribute = null;
        Move(0, 0);
        foreach (Cell cell in Place(width))
        {
            Attribute attribute = cell.Key is null
                ? cell.IsKeyText ? plainKey : bar
                : cell.IsKeyText ? keyButton : button;
            if (runAttribute is { } previous && !previous.Equals(attribute))
            {
                DrawRun(run, previous);
            }

            runAttribute = attribute;
            run.Append(cell.Text);
        }

        if (runAttribute is { } last)
        {
            DrawRun(run, last);
        }

        return true;
    }

    /// <summary>Draws a run of graphemes in an attribute, at the cursor, and clears the run.</summary>
    private void DrawRun(StringBuilder run, Attribute attribute)
    {
        SetAttribute(attribute);
        AddStr(run.ToString());
        run.Clear();
    }

    /// <summary>
    /// The graphemes as drawn in a line of <paramref name="width"/> columns: the left text in the columns the right part leaves less a gap
    /// of <see cref="RightPartLayout.Gap"/> columns, the gap, and the right part at the right edge (or cut to the width when the line is
    /// narrower than it). Each column of the line is in one cell. The gap has no key.
    /// </summary>
    private List<Cell> Place(int width)
    {
        Hint left = EffectiveLeft();
        var cells = new List<Cell>();
        if (_right.Length == 0)
        {
            AddPart(cells, left.Text, left.Targets, width, 0, !_message);
            return cells;
        }

        int rightWidth = TextWidth.Columns(_right);
        int rightStart = Math.Max(0, width - rightWidth);

        // When no left text fits beside the gap, the left text is cut to the columns before the right part, as it was before the gap.
        int leftColumns = rightStart - RightPartLayout.Gap > 0 ? rightStart - RightPartLayout.Gap : rightStart;
        AddPart(cells, left.Text, left.Targets, leftColumns, 0, !_message);
        AddPart(cells, string.Empty, [], rightStart - leftColumns, leftColumns);
        AddPart(cells, _right, _rightTargets, Math.Min(width, rightWidth), rightStart, true);
        return cells;
    }

    /// <summary>
    /// Adds the part, cut to <paramref name="columns"/> and padded with plain cells to that width, from <paramref name="startColumn"/>.
    /// A grapheme of the cut text takes the key of the target that covers its character index in the text. The padding has no key.
    /// </summary>
    private static void AddPart(List<Cell> cells, string text, IReadOnlyList<HintTarget> targets, int columns, int startColumn, bool plainHints = false)
    {
        string cut = TextWidth.Truncate(text, columns);
        int column = startColumn;
        HintTarget? previousTarget = null;
        int keyTextEnd = 0;
        foreach ((int offset, int length, int cellWidth) in TextWidth.Graphemes(cut))
        {
            HintTarget? target = TargetOf(targets, offset);
            if (target != previousTarget)
            {
                keyTextEnd = target is { } bound
                    ? bound.Start + KeyHints.KeyTextLength(text.AsSpan(bound.Start, bound.Length)) : 0;
                previousTarget = target;
            }
            // Some dialogs show a row of shortcuts without click targets. Preserve
            // their ordinary background and split the labels at the usual separator.
            if (plainHints && targets.Count == 0 && (offset == 0 || text.AsSpan(0, offset).EndsWith(KeyHints.Separator)))
                keyTextEnd = offset + KeyHints.KeyTextLength(text.AsSpan(offset));
            cells.Add(new Cell(cut.Substring(offset, length), column, cellWidth, target?.Key, offset < keyTextEnd));
            column += cellWidth;
        }

        for (int pad = Math.Max(0, columns) - TextWidth.Columns(cut); pad > 0; pad--)
        {
            cells.Add(new Cell(" ", column, 1, null, false));
            column++;
        }
    }

    /// <summary>The key of the target covering the character at <paramref name="index"/>, or null when none does.</summary>
    private static HintTarget? TargetOf(IReadOnlyList<HintTarget> targets, int index)
    {
        foreach (HintTarget target in targets)
        {
            if (index >= target.Start && index < target.Start + target.Length)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>The key that a click on the display column performs in a line of <paramref name="width"/> columns, or null for none.</summary>
    /// <param name="column">The display column, from the left edge of the line.</param>
    /// <param name="width">The width of the line.</param>
    internal Key? KeyAt(int column, int width)
    {
        foreach (Cell cell in Place(width))
        {
            if (column >= cell.Column && column < cell.Column + cell.Width)
            {
                return cell.Key;
            }
        }

        return null;
    }

    private const MouseFlags LeftPressOrRelease = MouseFlags.LeftButtonPressed | MouseFlags.LeftButtonReleased;

    /// <summary>The left click flags: a single, a double and a triple click, each sent once for its release.</summary>
    private const MouseFlags LeftClick = MouseFlags.LeftButtonClicked | MouseFlags.LeftButtonDoubleClicked | MouseFlags.LeftButtonTripleClicked;

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse) => HandleMouse(mouse) || base.OnMouseEvent(mouse);

    /// <summary>
    /// Performs the key under a left click, the click of the release. The key is not performed on the press: a key may open a menu, and the
    /// release and the click that Terminal.Gui synthesizes from it would then arrive after the menu is open, outside it, and close it. A
    /// quick second click arrives as a double click, which performs the key once for that click. A left press, release or click on the line
    /// returns <c>true</c>, whether or not it had a target.
    /// </summary>
    /// <param name="mouse">The mouse event.</param>
    internal bool HandleMouse(Mouse mouse)
    {
        if ((mouse.Flags & (LeftPressOrRelease | LeftClick)) == 0 || mouse.Position is not { } position)
        {
            return false;
        }

        if ((mouse.Flags & LeftClick) != 0 && KeyAt(position.X, Viewport.Width) is { } key)
        {
            // A subscriber that handles the key sets its Handled, and the keyboard drops a key that is already handled. The target
            // keeps one Key instance for every click, so each click raises a fresh copy with Handled cleared.
            App?.Keyboard.RaiseKeyDownEvent(new Key(key) { Handled = false });
        }

        return true;
    }
}
