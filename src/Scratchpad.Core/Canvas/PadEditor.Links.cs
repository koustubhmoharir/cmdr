namespace Scratchpad.Core.Canvas;

/// <summary>
/// The links of the texts: the one under the caret, those of the item or cell the cursor is on, the one shown at a canvas cell
/// for the mouse, and the place where a fragment of a link leads.
/// </summary>
public sealed partial class PadEditor
{
    /// <summary>
    /// The destination of the link under the caret. The character after the caret decides, so a caret just before a link is on it,
    /// and one just after it is not. Null when the caret is on no link, and in source, where the links are text.
    /// </summary>
    public string? CaretLink() => Cursor is TextCursor { Source: false } text && LinkAtCaret(text) is { } link ? link.Url : null;

    /// <summary>
    /// The destinations of the links of the item or cell that the cursor is on, in order. Empty in a whole text, in source, and where
    /// the cursor is on no item or cell.
    /// </summary>
    public IReadOnlyList<string> ItemOrCellLinks()
    {
        TextPlace? place = Cursor switch
        {
            ItemCursor item => TextPlace.Item(item.Item),
            GridCursor cell => TextPlace.Cell(cell.Row, cell.Column),
            TextCursor { Source: false, Place.Kind: not TextPlaceKind.Whole } text => text.Place,
            _ => null,
        };
        if (place is not { } at || Find(((BlockBoundCursor)Cursor).Block) is not { } block)
        {
            return [];
        }

        return [.. _formatted.Links(KindOf(at), TextOf(block, at)).Select(link => link.Url)];
    }

    /// <summary>The destination of the link shown at a canvas cell, for a click, in whichever block is in front there. Null on a caption or where no link is shown.</summary>
    /// <param name="cell">The canvas cell.</param>
    public string? LinkAt(PadPoint cell) => Layout.CellAt(cell)?.Link;

    /// <summary>
    /// Puts the cursor where a fragment of a link leads: to the first anchor or heading in the texts, in the order of the file (items and
    /// cells too), with the caret at it; else to the block whose caption is the fragment, ignoring case and the blanks at its ends.
    /// A text block is gone to as the outline goes to it, and an item or cell is gone into. Returns false when nothing has the fragment,
    /// and the cursor stays where it is.
    /// </summary>
    /// <param name="fragment">The fragment of a link, without its <c>#</c>.</param>
    public bool GoToFragment(string fragment)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        if (FragmentCursor(fragment) is not { } target)
        {
            return false;
        }

        Command(Run.None, () => Select(target));
        return true;
    }

    // The link of the character after the caret, in the text the cursor is in.
    private TextLink? LinkAtCaret(TextCursor text)
    {
        if (Find(text.Block) is not { } block)
        {
            return null;
        }

        foreach (TextLink link in _formatted.Links(KindOf(text.Place), TextOf(block, text.Place)))
        {
            if (link.Start <= text.Offset && text.Offset < link.End)
            {
                return link;
            }
        }

        return null;
    }

    // Where a fragment leads, or null: an anchor in a text, else the caption of a block.
    private PadCursor? FragmentCursor(string fragment)
    {
        foreach (PadBlock block in Pad.Blocks)
        {
            foreach ((TextPlace place, string text) in Texts(block))
            {
                if (_formatted.AnchorOffset(KindOf(place), text, fragment) is not { } at)
                {
                    continue;
                }

                return block is TextBlock ? OnFirstCell(block) : new TextCursor(block.Id, place, at, at, null);
            }
        }

        string wanted = fragment.Trim();
        return Pad.Blocks.FirstOrDefault(block => string.Equals(block.Caption?.Trim(), wanted, StringComparison.OrdinalIgnoreCase)) is { } captioned
            ? OnFirstCell(captioned)
            : null;
    }

    // The texts of a block in their order: the text of a text block, the items of a list, the cells of a grid row by row.
    private static List<(TextPlace Place, string Text)> Texts(PadBlock block)
    {
        var texts = new List<(TextPlace, string)>();
        switch (block)
        {
            case TextBlock text:
                texts.Add((TextPlace.Whole, text.Content));
                break;
            case ListBlock list:
                for (int index = 0; index < list.Items.Length; index++)
                {
                    texts.Add((TextPlace.Item(index), list.Items[index].Text));
                }

                break;
            case GridBlock grid:
                for (int row = 0; row < grid.Rows.Length; row++)
                {
                    for (int column = 0; column < grid.Rows[row].Length; column++)
                    {
                        texts.Add((TextPlace.Cell(row, column), grid.Rows[row][column]));
                    }
                }

                break;
        }

        return texts;
    }
}
