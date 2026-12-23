using System.Collections.Immutable;
using System.Text;
using Mdedit.Core.Asciidoc;

namespace Scratchpad.Core;

/// <summary>
/// Reads a bullet list: items with <c>*</c> markers, as many as the level and one, and the lines of their texts. Empty lines
/// between two items are part of the list.
/// </summary>
internal static class ListSyntax
{
    /// <summary>Reads the list whose first item is on line <paramref name="first"/>.</summary>
    public static ListBlock Read(SourceLines lines, int first, out int last)
    {
        var items = ImmutableArray.CreateBuilder<ListItem>();
        var text = new StringBuilder();
        int level = -1;
        last = first;
        int index = first;
        while (index < lines.Count)
        {
            ReadOnlySpan<char> line = lines.Content(index);
            if (line.IsEmpty)
            {
                int next = index + 1;
                while (next < lines.Count && lines.IsBlank(next))
                {
                    next++;
                }

                if (next >= lines.Count || !IsMarker(lines.Content(next), out _, out _))
                {
                    break;
                }

                index = next;
                continue;
            }

            if (IsMarker(line, out int stars, out int start))
            {
                if (stars > level + 2)
                {
                    throw new PadSyntaxException(
                        index, level < 0 ? "The first list item must have one *" : "This list item skips a level");
                }

                if (level >= 0)
                {
                    items.Add(new ListItem(level, text.ToString()));
                    text.Clear();
                }

                level = stars - 1;
                text.Append(LineText.Decode(line[start..], LinePlace.ItemStart, level == 0));
            }
            else if (LineText.BreaksItem(line))
            {
                throw new PadSyntaxException(index, Reason(line));
            }
            else if (index == first + 1 && LineRules.SetextLevel(lines.Content(first), line) >= 0)
            {
                throw new PadSyntaxException(index, "The first two lines of this list read as a section title");
            }
            else
            {
                text.Append('\n').Append(LineText.Decode(line, LinePlace.Continuation));
            }

            last = index++;
        }

        items.Add(new ListItem(level, text.ToString()));
        return new ListBlock { Items = items.ToImmutable() };
    }

    /// <summary>A line of asterisks at its start, blanks and text.</summary>
    private static bool IsMarker(ReadOnlySpan<char> line, out int stars, out int textStart)
    {
        stars = Chars.Repeats(line, '*');
        textStart = stars + Chars.Blanks(line, stars);
        return stars > 0 && textStart > stars && textStart < line.Length;
    }

    private static string Reason(ReadOnlySpan<char> line) =>
        line is "+" ? "A list continuation (+) is not supported"
        : line.StartsWith("//") ? "A comment is not supported in a block"
        : LineText.IsDirective(line) ? "A conditional or include directive is not supported in a block"
        : LineRules.ListItem(line) is not null ? "This kind of list is not supported"
        : LineRules.Delimiter(line) is not null ? "A block inside a list item is not supported"
        : "This line in a list item is not read as its text";
}
