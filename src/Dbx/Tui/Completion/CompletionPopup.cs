using Dbx.Core.Language;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The completion popup: a list of the session's items drawn over the editor. Each row is a gutter of two columns, which holds the arrow on the
/// selected row; then the item's kind symbol (see <see cref="CompletionKinds"/>), a space, and the text. The selected row has the selection
/// background only in <see cref="CompletionMode.Committing"/>. The popup never takes the focus, so the editor keeps the keys. A click on a row
/// reports its item (<see cref="ItemClicked"/>); the wheel scrolls the rows.
/// </summary>
/// <remarks>
/// The popup's colours are those of the dialogs (<see cref="AppLook.DialogScheme"/>): the normal rows on the dialog background, which differs
/// from the editor's, so the popup reads as a popup, and the selection in the dialogs' focus blue. The owner places the popup and sets its size
/// (see <see cref="QueryEditor"/>); the popup draws the session's rows from the first visible one.
/// </remarks>
internal sealed class CompletionPopup : View
{
    /// <summary>The columns of the gutter, which holds the arrow and a space.</summary>
    private const int GutterWidth = 2;

    /// <summary>The columns of the kind symbol and the space after it, before the text.</summary>
    private const int KindWidth = 2;

    /// <summary>The rows the wheel scrolls at a notch.</summary>
    private const int WheelRows = 3;

    /// <summary>The arrow on the selected row: U+25B8. The usual U+25BA (►) has an ambiguous East Asian width, so it is not used.</summary>
    private const string Arrow = "▸";

    /// <summary>The colour of the rows: the dialog background, distinct from the editor's.</summary>
    private static readonly Attribute Normal = AppLook.DialogScheme.Normal;

    /// <summary>The colour of the selected row in committing mode: the dialog focus blue.</summary>
    private static readonly Attribute Selection = AppLook.DialogScheme.Focus;

    private readonly CompletionSession _session;

    /// <summary>Creates the popup, hidden and not focusable, over a session.</summary>
    /// <param name="session">The session whose items the popup draws.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <c>null</c>.</exception>
    public CompletionPopup(CompletionSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        CanFocus = false;
        Visible = false;
    }

    /// <summary>Raised when a row is clicked, with the index of its item in the session's result.</summary>
    public event Action<int>? ItemClicked;

    /// <summary>The width a popup needs for its items: the longest item, the gutter, the kind symbol and one column to spare on the right.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The width in columns; zero when there are no items.</returns>
    public static int WidthFor(IReadOnlyList<CompletionItem> items) =>
        items.Count == 0 ? 0 : items.Max(item => TextWidth.Columns(item.Text)) + GutterWidth + KindWidth + 1;

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        CompletionResult? result = _session.Result;
        for (int y = 0; y < height; y++)
        {
            Move(0, y);
            if (result is null || y >= _session.VisibleRows)
            {
                SetAttribute(Normal);
                AddStr(new string(' ', width));
                continue;
            }

            int index = _session.FirstVisible + y;
            CompletionItem item = result.Items[index];
            bool selected = index == _session.Selected;
            Attribute row = selected && _session.Mode == CompletionMode.Committing ? Selection : Normal;
            SetAttribute(row);
            AddStr(TextWidth.Fit(selected ? Arrow : string.Empty, GutterWidth));

            // The symbol keeps the colour of its role on the row's background, so that it reads the same on the selected row. The role is the popup's
            // own scheme's (the window's, as the editor's highlighting uses), because the dialog scheme has no code colours.
            (string symbol, VisualRole role) = CompletionKinds.Of(item.Kind);
            SetAttribute(row with { Foreground = GetAttributeForRole(role).Foreground });
            AddStr(TextWidth.Fit(symbol, 1));
            SetAttribute(row);
            AddStr(TextWidth.Fit(" ", 1));
            AddStr(TextWidth.Fit(item.Text, Math.Max(0, width - GutterWidth - KindWidth)));
        }

        return true;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown) || mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            _session.Scroll(mouse.Flags.HasFlag(MouseFlags.WheeledDown) ? WheelRows : -WheelRows);
            SetNeedsDraw();
            return true;
        }

        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } at)
        {
            return base.OnMouseEvent(mouse);
        }

        if (at.Y < _session.VisibleRows)
        {
            ItemClicked?.Invoke(_session.FirstVisible + at.Y);
        }

        return true;
    }
}
