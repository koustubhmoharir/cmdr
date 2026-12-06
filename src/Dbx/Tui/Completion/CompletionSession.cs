using Dbx.Core.Language;

namespace Dbx.Tui;

/// <summary>
/// How the completion popup was opened, and so what Tab, Enter and Space do with its selection. <see cref="Suggesting"/> is the popup that
/// opens by itself; <see cref="Committing"/> is the one Ctrl+Space opens, or any one whose selection the user moved.
/// </summary>
internal enum CompletionMode
{
    /// <summary>The popup opened by itself and the selection has not moved. Its selected item has no background, only the arrow.</summary>
    Suggesting,

    /// <summary>The popup was opened with Ctrl+Space, or its selection was moved. Its selected item has the selection background.</summary>
    Committing,
}

/// <summary>
/// The state of the completion popup: whether it is open, its mode, the offered result, the selected item and the first visible row. It holds
/// at most <see cref="MaxRows"/> rows at a time and keeps the selection among them. Pure: no views.
/// </summary>
/// <remarks>
/// Moving the selection, scrolling and a Ctrl+Space each switch the popup to <see cref="CompletionMode.Committing"/>, and never wrap: the
/// selection stops at the first and the last item. A refilter keeps the selected item when the new result still offers its text, and else
/// selects the first item.
/// </remarks>
internal sealed class CompletionSession
{
    /// <summary>The most rows the popup shows at once.</summary>
    public const int MaxRows = 10;

    /// <summary>The result the popup shows, or null when the popup is closed.</summary>
    public CompletionResult? Result { get; private set; }

    /// <summary>The mode of the open popup. Meaningless while it is closed.</summary>
    public CompletionMode Mode { get; private set; } = CompletionMode.Suggesting;

    /// <summary>The index of the selected item in <see cref="Result"/>'s items. Zero while the popup is closed.</summary>
    public int Selected { get; private set; }

    /// <summary>The index of the item shown in the first row of the popup.</summary>
    public int FirstVisible { get; private set; }

    /// <summary>Whether the popup is open.</summary>
    public bool IsOpen => Result is not null;

    /// <summary>The number of items of the open result, or zero while the popup is closed.</summary>
    public int Count => Result?.Items.Count ?? 0;

    /// <summary>The number of rows the popup shows: the items, at most <see cref="MaxRows"/>.</summary>
    public int VisibleRows => Math.Min(MaxRows, Count);

    /// <summary>The text of the selected item, or null while the popup is closed.</summary>
    public string? SelectedItem => Result is null ? null : Result.Items[Selected].Text;

    /// <summary>
    /// Opens the popup on a result, with the first item selected and the first row showing.
    /// </summary>
    /// <param name="result">The result to offer. Its items are never empty.</param>
    /// <param name="mode">The mode the popup opens in.</param>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <c>null</c>.</exception>
    public void Open(CompletionResult result, CompletionMode mode)
    {
        ArgumentNullException.ThrowIfNull(result);
        Result = result;
        Mode = mode;
        Selected = 0;
        FirstVisible = 0;
    }

    /// <summary>
    /// Replaces the offered result of the open popup. The selected item stays selected when the new result still offers its text, and else
    /// the first item is selected. A null result closes the popup, as no item is offered.
    /// </summary>
    /// <param name="result">The new result, or null.</param>
    /// <exception cref="InvalidOperationException">The popup is closed: only an open popup is refiltered.</exception>
    public void Refilter(CompletionResult? result)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Only an open completion popup is refiltered.");
        }

        if (result is null)
        {
            Close();
            return;
        }

        CompletionItem? kept = Result is null ? null : Result.Items[Selected];
        int index = 0;
        if (kept is not null)
        {
            for (int i = 0; i < result.Items.Count; i++)
            {
                if (result.Items[i] == kept)
                {
                    index = i;
                    break;
                }
            }
        }

        Result = result;
        Selected = index;
        FirstVisible = Math.Clamp(FirstVisible, 0, Math.Max(0, Count - VisibleRows));
        EnsureSelectedVisible();
    }

    /// <summary>
    /// Makes the open popup Committing, with its selection and rows as they are: the Ctrl+Space on a popup that is open. Does nothing when
    /// the popup is closed.
    /// </summary>
    public void Commit()
    {
        if (IsOpen)
        {
            Mode = CompletionMode.Committing;
        }
    }

    /// <summary>
    /// Moves the selection by a number of items, clamped at the first and the last item (no wrap), and scrolls the rows to keep it visible.
    /// The popup becomes Committing. Does nothing when the popup is closed.
    /// </summary>
    /// <param name="delta">The number of items to move: negative up, positive down.</param>
    public void Move(int delta)
    {
        if (!IsOpen)
        {
            return;
        }

        Mode = CompletionMode.Committing;
        Selected = Math.Clamp(Selected + delta, 0, Count - 1);
        EnsureSelectedVisible();
    }

    /// <summary>
    /// Moves the selection by a page: as many items as the popup has rows. Clamped as <see cref="Move"/> is.
    /// </summary>
    /// <param name="direction">-1 for a page up, 1 for a page down.</param>
    public void MovePage(int direction)
    {
        Move(direction * Math.Max(1, VisibleRows));
    }

    /// <summary>
    /// Scrolls the rows by a number of items, clamped so that the last row does not pass the last item. The selection moves into the new
    /// rows when it has left them, so that the selection is always visible. The popup becomes Committing.
    /// </summary>
    /// <param name="delta">The number of rows to scroll: negative up, positive down.</param>
    public void Scroll(int delta)
    {
        if (!IsOpen)
        {
            return;
        }

        Mode = CompletionMode.Committing;
        FirstVisible = Math.Clamp(FirstVisible + delta, 0, Math.Max(0, Count - VisibleRows));
        Selected = Math.Clamp(Selected, FirstVisible, FirstVisible + VisibleRows - 1);
    }

    /// <summary>Closes the popup. Its result, selection and rows are cleared.</summary>
    public void Close()
    {
        Result = null;
        Mode = CompletionMode.Suggesting;
        Selected = 0;
        FirstVisible = 0;
    }

    /// <summary>
    /// Scrolls the rows so that the selected item is among them: when the selection is above the first row, the first row becomes the
    /// selection; when below the last, the last row does.
    /// </summary>
    private void EnsureSelectedVisible()
    {
        if (Selected < FirstVisible)
        {
            FirstVisible = Selected;
        }
        else if (Selected >= FirstVisible + VisibleRows)
        {
            FirstVisible = Selected - VisibleRows + 1;
        }
    }
}
