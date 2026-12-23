using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mdedit.Core.Asciidoc;

namespace Scratchpad.Core;

/// <summary>A block as read, with the lines that its parts are on, counted from 0.</summary>
/// <param name="Block">The block, without its id and source.</param>
/// <param name="CaptionLine">The line of the caption, or -1.</param>
/// <param name="AttributeLine">The line of the attribute line.</param>
/// <param name="First">The first line of the construct.</param>
/// <param name="Last">The last line of the construct.</param>
/// <param name="Next">The line after the blank lines that follow the block.</param>
internal sealed record ReadBlock(PadBlock Block, int CaptionLine, int AttributeLine, int First, int Last, int Next);

/// <summary>Reads one block: its caption and attribute line, the construct below them and the blank lines after it.</summary>
internal static class BlockSyntax
{
    private const string NotInABlock = "This line is not in a block";
    private const string NoPosition = "The block has no position (x and y)";

    public static ReadBlock Read(SourceLines lines, int start)
    {
        int caption = -1;
        int attributes = -1;
        int index = start;
        for (; index < lines.Count; index++)
        {
            ReadOnlySpan<char> line = lines.Content(index);
            bool isCaption = LineRules.IsBlockTitle(line);
            bool isAttributes = !isCaption && line.StartsWith("[") && LineRules.IsBlockAttributes(line) && !line.StartsWith("[[");
            if (!isCaption && !isAttributes)
            {
                break;
            }

            // Below a list, a line with "::" would be a term in the list's last item.
            if ((isAttributes || attributes < 0) && LineRules.Description(line, null) is not null)
            {
                throw new PadSyntaxException(index, "This line can be read as a list term; put the caption below the attributes");
            }

            if (isCaption)
            {
                if (caption >= 0)
                {
                    throw new PadSyntaxException(index, "The block has a second caption");
                }

                caption = index;
            }
            else
            {
                if (attributes >= 0)
                {
                    throw new PadSyntaxException(index, "The block has a second attribute line");
                }

                attributes = index;
            }
        }

        bool described = index > start;
        if (index >= lines.Count || lines.IsBlank(index))
        {
            throw described
                ? new PadSyntaxException(index - 1, "There is no block on the line below")
                : new PadSyntaxException(index, NotInABlock);
        }

        ReadOnlySpan<char> first = lines.Content(index);
        DelimiterKind? delimiter = LineRules.Delimiter(first);
        bool sidebar = delimiter == DelimiterKind.Sidebar;
        bool table = delimiter == DelimiterKind.Table && first[0] == '|';
        bool list = !sidebar && first.StartsWith("*") && LineRules.Unordered(first) is not null && first is not "* * *";
        if (!sidebar && !table && !list)
        {
            throw new PadSyntaxException(
                index,
                !described ? NotInABlock
                : LineRules.ListItem(first) is not null ? "This kind of list is not supported"
                : "A block must be a sidebar, a bullet list or a table");
        }

        if (attributes < 0)
        {
            throw new PadSyntaxException(index, NoPosition);
        }

        string attributeLine = lines.Content(attributes).ToString();
        List<AttributeEntry> entries = Scratchpad.Core.AttributeLine.Parse(attributeLine);
        var named = new Dictionary<string, AttributeEntry>(StringComparer.Ordinal);
        foreach (AttributeEntry entry in entries)
        {
            if (entry.Name is not ("x" or "y" or "w" or "h" or "cols"))
            {
                continue;
            }

            if (!named.TryAdd(entry.Name, entry))
            {
                throw new PadSyntaxException(attributes, $"The block has {entry.Name} twice");
            }

            if (Scratchpad.Core.AttributeLine.HasTextAfterQuote(attributeLine, entry))
            {
                throw new PadSyntaxException(attributes, $"There is text after the value of {entry.Name}");
            }
        }

        if (!named.ContainsKey("x") || !named.ContainsKey("y"))
        {
            throw new PadSyntaxException(attributes, NoPosition);
        }

        PadBlock block;
        int last;
        if (sidebar)
        {
            last = Closing(lines, index);
            block = new TextBlock { Content = Joined(lines, index + 1, last) };
        }
        else if (table)
        {
            last = Closing(lines, index);
            block = TableSyntax.Read(lines, index + 1, last, attributes, entries);
        }
        else
        {
            block = ListSyntax.Read(lines, index, out last);
        }

        int next = last + 1;
        while (next < lines.Count && lines.IsBlank(next))
        {
            next++;
        }

        block = block with
        {
            Caption = caption < 0 ? null : Caption(lines.Content(caption)[1..]),
            X = Number(named["x"], attributes, -PadLimits.MaxCoordinate, PadLimits.MaxCoordinate),
            Y = Number(named["y"], attributes, -PadLimits.MaxCoordinate, PadLimits.MaxCoordinate),
            Width = named.TryGetValue("w", out AttributeEntry? w) ? Number(w, attributes, PadLimits.MinSize, PadLimits.MaxSize) : null,
            Height = named.TryGetValue("h", out AttributeEntry? h) ? Number(h, attributes, PadLimits.MinSize, PadLimits.MaxSize) : null,
        };
        return new ReadBlock(block, caption, attributes, index, last, next);
    }

    private static string? Caption(ReadOnlySpan<char> written)
    {
        string caption = LineText.Decode(written, LinePlace.Caption);
        return caption.Length == 0 ? null : caption;
    }

    private static int Number(AttributeEntry entry, int line, int minimum, int maximum) =>
        int.TryParse(entry.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)
            && entry.Value[0] != '+' && number >= minimum && number <= maximum
            ? number
            : throw new PadSyntaxException(line, string.Create(
                CultureInfo.InvariantCulture, $"{entry.Name} must be a whole number from {minimum} to {maximum}"));

    /// <summary>The line that closes the delimited block opened at <paramref name="opening"/>: the same line.</summary>
    private static int Closing(SourceLines lines, int opening)
    {
        ReadOnlySpan<char> delimiter = lines.Content(opening);
        for (int index = opening + 1; index < lines.Count; index++)
        {
            if (lines.Content(index).SequenceEqual(delimiter))
            {
                return index;
            }
        }

        throw new PadSyntaxException(opening, "The block is not closed");
    }

    private static string Joined(SourceLines lines, int from, int to)
    {
        var text = new StringBuilder();
        for (int index = from; index < to; index++)
        {
            if (index > from)
            {
                text.Append('\n');
            }

            text.Append(lines.Raw(index));
        }

        return text.ToString();
    }
}
