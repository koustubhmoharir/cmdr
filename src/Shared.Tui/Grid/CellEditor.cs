using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Grid;

/// <summary>What a cell's inline field asks the window for: a commit (and the move after it), a cancel, or the multi-line editor.</summary>
public enum CellFieldAction
{
    /// <summary>Enter: the value is written, and the cursor moves down.</summary>
    Commit,

    /// <summary>Tab: the value is written, and the cursor moves to the next cell.</summary>
    NextCell,

    /// <summary>Shift+Tab: the value is written, and the cursor moves to the previous cell.</summary>
    PreviousCell,

    /// <summary>Esc: the field closes and the cell keeps its value.</summary>
    Cancel,

    /// <summary>F2 or Shift+F2: the field closes, and the value is edited in the multi-line editor.</summary>
    Multiline,

    /// <summary>Ctrl+S: the value is written, as Enter writes it (the cursor does not move), and the document is saved.</summary>
    Save,
}

/// <summary>
/// The single-line field over a cell (or a header cell) of the grid. Enter, Tab, Shift+Tab, Esc, F2 and Shift+F2 are not the field's: they are raised
/// as a <see cref="CellFieldAction"/> for the window, which writes or cancels. Every other key is the text field's own.
/// </summary>
/// <remarks>
/// The field is as wide as its text plus two columns (the cursor and one spare), never narrower than the cell it covers, and at most the columns left
/// in the grid from its X, as the table editor's inline field is (see <c>InlineEditor</c> in cfgedit).
/// </remarks>
public sealed class CellField : TextField
{
    private readonly int _minWidth;

    /// <summary>Creates the field showing a text. The window places it over the cell.</summary>
    /// <param name="text">The text the field starts with.</param>
    /// <param name="minWidth">The narrowest the field is, in columns: the width of the cell it covers.</param>
    public CellField(string text, int minWidth)
    {
        _minWidth = Math.Max(1, minWidth);
        Text = text;
        Height = 1;
        Width = Dim.Func(_ => WidthForText());
    }

    /// <summary>Whether F2 and Shift+F2 request the multiline editor.</summary>
    public bool EnableMultiline { get; set; }

    /// <summary>Optional key that requests a save.</summary>
    public Key? SaveKey { get; set; }

    /// <summary>Optional key handler for specialized cell editors.</summary>
    public Func<Key, bool>? KeyHandler { get; set; }

    /// <summary>Raised when a key the window decides is pressed in the field.</summary>
    public event Action<CellFieldAction>? ActionRequested;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (KeyHandler?.Invoke(key) == true)
        {
            return true;
        }

        CellFieldAction? action = null;
        if (key == Key.Enter)
        {
            action = CellFieldAction.Commit;
        }
        else if (key == Key.Tab)
        {
            action = CellFieldAction.NextCell;
        }
        else if (key == Key.Tab.WithShift)
        {
            action = CellFieldAction.PreviousCell;
        }
        else if (key == Key.Esc)
        {
            action = CellFieldAction.Cancel;
        }
        else if (EnableMultiline && (key == Key.F2 || key == Key.F2.WithShift))
        {
            action = CellFieldAction.Multiline;
        }
        else if (SaveKey is not null && key == SaveKey)
        {
            action = CellFieldAction.Save;
        }

        if (action is not { } chosen)
        {
            return base.OnKeyDown(key);
        }

        ActionRequested?.Invoke(chosen);
        return true;
    }

    /// <inheritdoc/>
    protected override void OnTextChanged()
    {
        base.OnTextChanged();
        SetNeedsLayout();
    }

    // Two columns past the text (the cursor and one spare), at least the cell's width, and at most the columns left in the grid from the field's X.
    private int WidthForText()
    {
        int wanted = Math.Max(_minWidth, TextWidth.Columns(Text) + 2);
        if (SuperView is null)
        {
            return wanted;
        }

        int x = X.Has(out PosAbsolute absolute) ? absolute.Position : 0;
        int left = Math.Max(1, SuperView.Viewport.Width - x);
        return Math.Min(wanted, left);
    }
}
