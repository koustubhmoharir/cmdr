using System.Collections.Immutable;

namespace Scratchpad.Core.Canvas;

/// <summary>Commands on the items of a list.</summary>
public sealed partial class PadEditor
{
    /// <summary>
    /// Alt+arrow: moves items, changes their level, or moves the rows and columns of a grid.
    /// </summary>
    public bool Rearrange(PadDirection direction) => Cursor switch
    {
        ItemCursor item => Command(Run.None, () => direction switch
        {
            PadDirection.Left => ChangeLevel(item.Item, item.Anchor, -1),
            PadDirection.Right => ChangeLevel(item.Item, item.Anchor, 1),
            _ => MoveItems(item, direction == PadDirection.Down),
        }),
        GridCursor cell => Command(Run.None, () => direction is PadDirection.Up or PadDirection.Down
            ? MoveRows(cell, direction == PadDirection.Down ? 1 : -1)
            : MoveColumns(cell, direction == PadDirection.Right ? 1 : -1)),
        _ => false,
    };

    /// <summary>Inserts an item above or below the item that the cursor is on or in.</summary>
    public bool NewItem(bool above) => Owner(Cursor) is ItemCursor item && Command(Run.None, () => InsertItem(item, above));

    /// <summary>Removes the item that the cursor is on or in, with the items under it.</summary>
    public bool RemoveItem() => Owner(Cursor) is ItemCursor item && Command(Run.None, () => RemoveItems(item));

    /// <summary>Moves the item that the cursor is on or in down or up by one, with the items under it.</summary>
    public bool MoveItem(bool down) => Owner(Cursor) is ItemCursor item && Command(Run.None, () => MoveItems(item, down));

    /// <summary>The item after the last one under an item.</summary>
    private static int SubtreeEnd(ImmutableArray<ListItem> items, int item)
    {
        int end = item + 1;
        while (end < items.Length && items[end].Level > items[item].Level)
        {
            end++;
        }

        return end;
    }

    /// <summary>The selected items and those under them.</summary>
    private static (int First, int End) Group(ListBlock list, int item, int anchor)
    {
        int first = Math.Min(item, anchor);
        int end = first;
        for (int index = first; index <= Math.Max(item, anchor); index++)
        {
            end = Math.Max(end, SubtreeEnd(list.Items, index));
        }

        return (first, end);
    }

    /// <summary>
    /// Lowers the levels where they jump, together for items that were on one level and those under them.
    /// </summary>
    private static ImmutableArray<ListItem> Lowered(IEnumerable<ListItem> items)
    {
        var result = ImmutableArray.CreateBuilder<ListItem>();
        var above = new Stack<(int Was, int Is)>();
        foreach (ListItem item in items)
        {
            while (above.Count > 0 && above.Peek().Was >= item.Level)
            {
                above.Pop();
            }

            int level = above.Count == 0 ? 0 : Math.Min(item.Level, above.Peek().Is + 1);
            above.Push((item.Level, level));
            result.Add(level == item.Level ? item : item with { Level = level });
        }

        return result.ToImmutable();
    }

    private bool SetItems(ListBlock list, IEnumerable<ListItem> items, PadCursor cursor) =>
        Apply(Pad.With(list with { Items = Lowered(items) }), cursor);

    private bool SplitItem(TextCursor cursor)
    {
        var list = (ListBlock)Find(cursor.Block)!;
        int index = cursor.Place.Row;
        ListItem item = list.Items[index];
        bool children = SubtreeEnd(list.Items, index) > index + 1;
        if (item.Text.Length == 0 && item.Level > 0 && !children)
        {
            return SetItems(list, list.Items.SetItem(index, item with { Level = item.Level - 1 }), cursor);
        }

        string head = item.Text[..Math.Min(cursor.Offset, cursor.Anchor)];
        string tail = item.Text[Math.Max(cursor.Offset, cursor.Anchor)..];
        ImmutableArray<ListItem> items = list.Items
            .SetItem(index, item with { Text = head })
            .Insert(index + 1, new ListItem(children ? item.Level + 1 : item.Level, tail));
        return SetItems(list, items, cursor with { Place = TextPlace.Item(index + 1), Offset = 0, Anchor = 0, Wanted = null });
    }

    /// <summary>Joins an item and the one after it, with the caret at the seam.</summary>
    private bool JoinItems(TextCursor cursor, int first)
    {
        var list = (ListBlock)Find(cursor.Block)!;
        string head = list.Items[first].Text;
        string text = head + list.Items[first + 1].Text;
        int caret = Graphemes.Snap(text, head.Length);
        ImmutableArray<ListItem> items = list.Items.SetItem(first, list.Items[first] with { Text = text }).RemoveAt(first + 1);
        return SetItems(list, items, cursor with { Place = TextPlace.Item(first), Offset = caret, Anchor = caret, Wanted = null });
    }

    private bool InsertItem(ItemCursor cursor, bool above)
    {
        var list = (ListBlock)Find(cursor.Block)!;
        int at = above ? cursor.Item : SubtreeEnd(list.Items, cursor.Item);
        ImmutableArray<ListItem> items = list.Items.Insert(at, new ListItem(list.Items[cursor.Item].Level, string.Empty));
        return SetItems(list, items, new TextCursor(list.Id, TextPlace.Item(at), 0, 0, null) { Entry = cursor.Entry });
    }

    private bool RemoveItems(ItemCursor cursor)
    {
        var list = (ListBlock)Find(cursor.Block)!;
        (int first, int end) = Group(list, cursor.Item, cursor.Anchor);
        ImmutableArray<ListItem> items = list.Items.RemoveRange(first, end - first);
        if (items.IsEmpty)
        {
            // A list has an item: the last one is made empty instead.
            var empty = new ListItem(0, string.Empty);
            return list.Items is not [{ Level: 0, Text.Length: 0 }]
                && SetItems(list, [empty], cursor with { Item = 0, Anchor = 0 });
        }

        int next = Math.Min(first, items.Length - 1);
        return SetItems(list, items, cursor with { Item = next, Anchor = next });
    }

    private bool ChangeLevel(int item, int anchor, int step)
    {
        var list = (ListBlock)Find(((BlockBoundCursor)Cursor).Block)!;
        (int first, int end) = Group(list, item, anchor);
        bool possible = step > 0
            ? first > 0 && list.Items[first].Level <= list.Items[first - 1].Level
            : list.Items.Skip(first).Take(end - first).All(entry => entry.Level > 0);
        if (!possible)
        {
            return false;
        }

        ImmutableArray<ListItem>.Builder items = list.Items.ToBuilder();
        for (int index = first; index < end; index++)
        {
            items[index] = items[index] with { Level = items[index].Level + step };
        }

        return SetItems(list, items, Cursor);
    }

    /// <summary>Exchanges the selected items with the sibling before or after them.</summary>
    private bool MoveItems(ItemCursor cursor, bool down)
    {
        var list = (ListBlock)Find(cursor.Block)!;
        ImmutableArray<ListItem> items = list.Items;
        (int first, int end) = Group(list, cursor.Item, cursor.Anchor);
        int level = items[first].Level;
        if (items.Skip(first).Take(end - first).Any(entry => entry.Level < level))
        {
            return false;
        }

        int shift;
        IEnumerable<ListItem> moved;
        if (down)
        {
            if (end >= items.Length || items[end].Level != level)
            {
                return false;
            }

            int after = SubtreeEnd(items, end);
            shift = after - end;
            moved = items[..first].Concat(items[end..after]).Concat(items[first..end]).Concat(items[after..]);
        }
        else
        {
            int before = first - 1;
            while (before >= 0 && items[before].Level > level)
            {
                before--;
            }

            if (before < 0 || items[before].Level != level)
            {
                return false;
            }

            shift = before - first;
            moved = items[..before].Concat(items[first..end]).Concat(items[before..first]).Concat(items[end..]);
        }

        return SetItems(list, moved, cursor with { Item = cursor.Item + shift, Anchor = cursor.Anchor + shift });
    }
}
