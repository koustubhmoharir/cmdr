using Mdedit.Core;
using Mdedit.Core.Editing;

namespace Scratchpad.Core.Canvas;

/// <summary>Bold, italic and coloured text.</summary>
public sealed partial class PadEditor
{
    /// <summary>The message when a change would make the pad too large.</summary>
    public const string TooLarge = "The scratchpad would be larger than 1 MB";

    /// <summary>
    /// Makes text bold, or takes that off when all of it is: inside a text the selection or the word at the caret, else the whole text of the
    /// selected items or cells.
    /// </summary>
    /// <returns>The message when nothing could be done, or null.</returns>
    public string? ToggleBold() => Toggle(InlineFormat.Bold);

    /// <summary>As <see cref="ToggleBold"/>, for italic.</summary>
    public string? ToggleItalic() => Toggle(InlineFormat.Italic);

    /// <summary>Gives the same text as <see cref="ToggleBold"/> would format a colour combination.</summary>
    /// <param name="name">One of <see cref="PadTextColors.Names"/>, or null for none.</param>
    /// <returns>The message when nothing could be done, or null.</returns>
    public string? SetColor(string? name)
    {
        if (name is not null && !PadTextColors.Names.Contains(name))
        {
            throw new ArgumentException("Not a colour combination.", nameof(name));
        }

        return Format(PadTextColors.Format, _ => name);
    }

    private string? Toggle(InlineFormat format) =>
        Format(format, sources => sources.All(source => InlineFormatter.Has(source, 0, source.Text.Length, format) != false) ? null : InlineFormat.On);

    /// <param name="format">The format.</param>
    /// <param name="valueFor">The value to set in whole texts.</param>
    private string? Format(InlineFormat format, Func<IReadOnlyList<FormatSource>, string?> valueFor)
    {
        switch (Cursor)
        {
            case TextCursor text:
                return FormatInside(text, format, valueFor([]));

            case ItemCursor item:
                int first = Math.Min(item.Item, item.Anchor);
                int last = Math.Max(item.Item, item.Anchor);
                return FormatWhole(item, Enumerable.Range(first, last - first + 1).Select(TextPlace.Item), format, valueFor);

            case GridCursor cell:
                (int top, int bottom, int left, int right) = Selected((GridBlock)Find(cell.Block)!, cell);
                return FormatWhole(
                    cell,
                    Enumerable.Range(top, bottom - top + 1).SelectMany(row => Enumerable.Range(left, right - left + 1).Select(column => TextPlace.Cell(row, column))),
                    format,
                    valueFor);

            default:
                return InlineFormatter.NothingToFormat;
        }
    }

    private string? FormatInside(TextCursor cursor, InlineFormat format, string? color)
    {
        string old = TextOf(Find(cursor.Block)!, cursor.Place);
        if (!cursor.Source && cursor.Offset == cursor.Anchor)
        {
            int styleOffset = cursor.Editing is { HasUnnormalizedStyle: true, ActiveSpan: { } active } ? active.Start : cursor.Offset;
            AsciidocStyle style = _typingStyle ?? AsciidocEditing.StyleAt(_formatted.FormatSource(KindOf(cursor.Place), old), styleOffset);
            _typingStyle = format.Kind == InlineFormatKind.Role ? style with { Color = color }
                : format == InlineFormat.Bold ? style with { Bold = !style.Bold } : style with { Italic = !style.Italic };
            Cursor = cursor with { Editing = null };
            _run = Run.None;
            Show(false);
            return null;
        }

        FormatSource source = _formatted.FormatSource(KindOf(cursor.Place), old);
        int start = Math.Min(cursor.Offset, cursor.Anchor);
        int end = Math.Max(cursor.Offset, cursor.Anchor);
        bool selected = start != end;
        IDocumentSyntax syntax = AsciidocSyntax.Instance;
        FormatResult result = (format.Kind == InlineFormatKind.Role, selected) switch
        {
            (true, true) => InlineFormatter.Set(syntax, source, start, end, format, color),
            (true, false) => InlineFormatter.SetAt(syntax, source, cursor.Offset, format, color),
            (false, true) => InlineFormatter.Toggle(syntax, source, start, end, format),
            _ => InlineFormatter.ToggleAt(syntax, source, cursor.Offset, format, canType: true),
        };
        if (result.Refusal is not null)
        {
            return result.Refusal;
        }

        (int caret, int anchor) = !selected ? (result.Caret, result.Caret)
            : cursor.Offset == end ? (result.End, result.Start) : (result.Start, result.End);
        TextCursor placed = cursor with { Offset = Graphemes.Snap(result.Text, caret), Anchor = Graphemes.Snap(result.Text, anchor), Wanted = null, Editing = null };
        return Command(Run.None, () => Apply(
            result.Text == old ? Pad : Pad.With(WithText(Find(cursor.Block)!, cursor.Place, result.Text)), placed)) ? null : TooLarge;
    }

    private string? FormatWhole(
        ContentCursor cursor,
        IEnumerable<TextPlace> places,
        InlineFormat format,
        Func<IReadOnlyList<FormatSource>, string?> valueFor)
    {
        PadBlock block = Find(cursor.Block)!;
        List<(TextPlace Place, FormatSource Source)> texts = [.. places
            .Select(place => (place, _formatted.FormatSource(KindOf(place), TextOf(block, place))))
            .Where(text => !string.IsNullOrWhiteSpace(text.Item2.Text))];
        string? value = valueFor([.. texts.Select(text => text.Source)]);
        PadBlock changed = block;
        foreach ((TextPlace place, FormatSource source) in texts)
        {
            FormatResult result = InlineFormatter.Set(AsciidocSyntax.Instance, source, 0, source.Text.Length, format, value);
            if (result.Refusal is not null)
            {
                return result.Refusal;
            }

            if (result.Text != source.Text)
            {
                changed = WithText(changed, place, result.Text);
            }
        }

        if (texts.Count == 0)
        {
            return InlineFormatter.NothingToFormat;
        }

        return ReferenceEquals(changed, block) || Command(Run.None, () => Apply(Pad.With(changed), cursor)) ? null : TooLarge;
    }

    private static FormattedKind KindOf(TextPlace place) => place.Kind switch
    {
        TextPlaceKind.Whole => FormattedKind.Block,
        TextPlaceKind.Item => FormattedKind.Item,
        _ => FormattedKind.Cell,
    };
}
