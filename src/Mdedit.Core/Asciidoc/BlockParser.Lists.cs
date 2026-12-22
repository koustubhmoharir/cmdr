using System.Globalization;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Lists. An item is the text of its marker line and the lines that belong to it, which are collected by the rules of
/// Asciidoctor (a sibling marker ends them, a <c>+</c> line attaches a block, an empty line ends what is not a nested list or
/// indented text) and then parsed like a document of their own. A list has no node: its items are nodes side by side.
/// </summary>
internal sealed partial class BlockParser
{
    private enum Continuation
    {
        Inactive,
        Active,
        Frozen,
    }

    private void List(LineReader reader, List<Node> nodes, BlockMetadata metadata, ListMatch first)
    {
        int count = nodes.Count;
        _depth++;
        if (first.Kind == ListKind.Description)
        {
            Descriptions(reader, nodes, first);
        }
        else
        {
            Items(reader, nodes, metadata, first);
        }

        _depth--;
        if (nodes.Count > count)
        {
            nodes[count].Id ??= metadata.Id;
            nodes[count].Reftext ??= metadata.Reftext;
        }
    }

    private static ListMatch? Match(ReadOnlySpan<char> line, ListKind kind, string sibling) => kind switch
    {
        ListKind.Unordered => LineRules.Unordered(line),
        ListKind.Ordered => LineRules.Ordered(line),
        ListKind.Callout => LineRules.Callout(line),
        _ => LineRules.Description(line, sibling),
    };

    private static bool IsSibling(ReadOnlySpan<char> line, ListKind kind, string sibling) =>
        Match(line, kind, sibling) is { } match && match.Marker == sibling;

    /// <summary>The items of a bullet, ordered or callout list.</summary>
    private void Items(LineReader reader, List<Node> nodes, BlockMetadata metadata, ListMatch first)
    {
        ListKind kind = first.Kind;
        int number = int.TryParse(metadata.Get("start"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int start)
            ? Math.Clamp(start, -999_999_999, 999_999_999)
            : 1;
        bool bibliography = kind == ListKind.Unordered && (_bibliography || metadata.Style == "bibliography");
        int automatic = 0;
        while (reader.HasMore && Match(reader.Content(reader.Peek()), kind, first.Marker) is { } match)
        {
            Line line = reader.Read();
            bool written = !(kind == ListKind.Ordered && match.Marker[0] == '.');
            // A callout <.> takes the next number of its list, the digit standing where the dot is.
            bool numbered = kind == ListKind.Callout && _text.AsSpan(line.Start + match.MarkerStart, match.MarkerLength) is "<.>";
            var item = new ContainerNode
            {
                Attributes = _attributes,
                Shape = kind == ListKind.Unordered ? ContainerShape.Bullet : ContainerShape.Ordered,
                Marker = kind == ListKind.Unordered ? null
                    : numbered ? "<" + (++automatic).ToString(CultureInfo.InvariantCulture) + ">"
                    : written ? _text.Substring(line.Start + match.MarkerStart, match.MarkerLength)
                    : number.ToString(CultureInfo.InvariantCulture) + ".",
                MarkerOffset = written && kind != ListKind.Unordered ? line.Start + match.MarkerStart : -1,
                Start = line.Start,
                End = line.End,
            };
            number++;
            nodes.Add(item);

            Line text = line.Skip(match.TextStart);
            Line? checkbox = null;
            ReadOnlySpan<char> content = reader.Content(text);
            if (kind == ListKind.Unordered && (content.StartsWith("[ ] ") || content.StartsWith("[x] ") || content.StartsWith("[*] ")))
            {
                checkbox = text with { End = text.Start + 3 };
                text = text.Skip(4);
            }

            ItemBody(reader, item, kind, match.Marker, text, checkbox, bibliography);
            SkipToSibling(reader, nodes, kind, first.Marker);
        }
    }

    /// <summary>The terms of a description list, each with its description when it has one.</summary>
    private void Descriptions(LineReader reader, List<Node> nodes, ListMatch first)
    {
        string delimiter = first.Marker;

        // The first item is what made this a list; the rules for its siblings are narrower (":::" is a term, but no sibling).
        ListMatch? next = first;
        while (next is { } match)
        {
            Line line = reader.Read();
            Line term = line with { Start = line.Start + match.MarkerStart, End = line.Start + match.MarkerStart + match.MarkerLength };
            while (term.End > term.Start && Chars.IsBlank(_text[term.End - 1]))
            {
                term = term with { End = term.End - 1 };
            }

            nodes.Add(new TextNode
            {
                Attributes = _attributes,
                Lines = [term],
                Flags = InlineStyle.Strong,
                IsTerm = true,
                Tight = true,
                Start = term.Start,
                End = term.End,
            });
            var description = new ContainerNode { Attributes = _attributes, Shape = ContainerShape.Indent, Start = line.Start, End = line.End };
            Line? text = match.TextStart < 0 ? null : line.Skip(match.TextStart);

            // A term with nothing under it before the next term shares that term's description, so it gets no description of its own.
            ItemBody(reader, description, ListKind.Description, delimiter, text, null, bibliography: false);
            if (description.Children.Count > 0)
            {
                nodes.Add(description);
            }

            SkipToSibling(reader, nodes, ListKind.Description, delimiter);
            next = reader.HasMore ? LineRules.Description(reader.Content(reader.Peek()), delimiter) : null;
        }
    }

    /// <summary>
    /// Skips the empty lines between two items. Conditional directives there do not end the list, which goes on after them; they
    /// are raw lines between the items.
    /// </summary>
    private void SkipToSibling(LineReader reader, List<Node> nodes, ListKind kind, string sibling)
    {
        reader.SkipBlank();
        int position = reader.Position;
        bool conditional = false;
        while (reader.HasMore && (reader.Peek().IsEmpty || LineRules.IsConditional(reader.Content(reader.Peek()))))
        {
            conditional |= !reader.Read().IsEmpty;
        }

        bool goesOn = conditional && reader.HasMore && Match(reader.Content(reader.Peek()), kind, sibling) is not null;
        reader.Position = position;
        if (!goesOn)
        {
            return;
        }

        while (reader.Peek().IsEmpty || LineRules.IsConditional(reader.Content(reader.Peek())))
        {
            Line line = reader.Read();
            if (line.IsEmpty)
            {
                CloseRaw(nodes);
            }
            else
            {
                AddRaw(nodes, line);
            }
        }

        CloseRaw(nodes);
    }

    /// <summary>Reads what belongs to an item after its marker line and adds it to the item's container.</summary>
    private void ItemBody(LineReader reader, ContainerNode item, ListKind kind, string sibling, Line? text, Line? checkbox, bool bibliography)
    {
        bool hasText = text is not null;
        var lines = new LineReader(_text, ItemLines(reader, kind, sibling, hasText));
        bool adjacent = false;
        if (lines.HasMore)
        {
            int comments = 0;
            while (lines.PeekAt(comments) is { } line && !line.IsEmpty && LineRules.IsLineComment(lines.Content(line)))
            {
                comments++;
            }

            if (lines.PeekAt(comments) is { } subsequent)
            {
                if (!subsequent.IsEmpty)
                {
                    adjacent = true;
                    hasText &= kind == ListKind.Description;
                }

                Next(lines, item.Children, new BlockContext(TextOnly: !hasText, List: kind));
            }

            while (lines.HasMore)
            {
                Next(lines, item.Children, new BlockContext(List: kind));
            }
        }

        // The paragraph right under the marker line is part of the item's text.
        var principal = new List<Line>();
        if (text is { } first)
        {
            principal.Add(first);
        }

        // The text is above what the item holds, so it has the attributes of the marker line, not those the item's blocks set.
        bool hardBreaks = item.Attributes.Has("hardbreaks-option");
        if (adjacent && item.Children is [TextNode { HeadingLevel: 0, BlockImage: false, IsTerm: false, Prefix: null } folded, ..])
        {
            principal.AddRange(folded.Lines);
            hardBreaks |= folded.HardBreaks;
            item.Children.RemoveAt(0);
        }

        if (principal.Count > 0)
        {
            item.Children.Insert(0, new TextNode
            {
                Attributes = item.Attributes,
                Lines = principal,
                Tight = true,
                HardBreaks = hardBreaks,
                Checkbox = checkbox,
                Bibliography = bibliography,
                Start = checkbox?.Start ?? principal[0].Start,
                End = principal[^1].End,
            });
        }

        if (item.Children.Count > 0)
        {
            item.End = Math.Max(item.End, item.Children[^1].End);
        }
    }

    /// <summary>The lines after an item's marker line that belong to the item: Asciidoctor's <c>read_lines_for_list_item</c>.</summary>
    private static List<Line> ItemLines(LineReader reader, ListKind kind, string sibling, bool hasText)
    {
        var buffer = new List<Line>();
        var continuation = Continuation.Inactive;
        bool nested = false;
        bool description = kind == ListKind.Description;
        int detached = -1;
        int previous = -1;

        void Add(Line added)
        {
            previous = buffer.Count;
            buffer.Add(added);
        }

        // Whether the line starts a list inside the item; a term with no text of its own makes the item wait for text.
        void Note(ReadOnlySpan<char> content)
        {
            if (!nested && (LineRules.Unordered(content) is not null || LineRules.Ordered(content) is not null))
            {
                nested = true;
            }
            else if (LineRules.Description(content, null) is { } term)
            {
                nested = true;
                hasText &= term.TextStart >= 0;
            }
        }

        while (reader.HasMore)
        {
            Line line = reader.Read();
            ReadOnlySpan<char> content = reader.Content(line);
            if (IsSibling(content, kind, sibling))
            {
                reader.Position--;
                break;
            }

            if (content is "+")
            {
                line = line with { IsContinuation = true };
            }

            if (LineRules.IsConditional(content))
            {
                buffer.Add(line);
                continue;
            }

            Line? last = previous < 0 ? null : buffer[previous];
            if (last is { IsContinuation: true } marker)
            {
                if (continuation == Continuation.Inactive)
                {
                    continuation = Continuation.Active;
                    hasText = true;
                    if (!nested)
                    {
                        buffer[previous] = marker with { End = marker.Start };
                    }
                }

                if (line.IsContinuation)
                {
                    if (continuation != Continuation.Frozen)
                    {
                        continuation = Continuation.Frozen;
                        Add(line);
                    }

                    continue;
                }
            }

            if (LineRules.Delimiter(content) is { } delimiter)
            {
                if (continuation != Continuation.Active)
                {
                    reader.Position--;
                    break;
                }

                Add(line);
                while (reader.HasMore)
                {
                    Line inside = reader.Read();
                    Add(inside);
                    if (delimiter == DelimiterKind.Fenced ? reader.Content(inside) is "```" : reader.Content(inside).SequenceEqual(content))
                    {
                        break;
                    }
                }

                continuation = Continuation.Inactive;
            }
            else if (description && continuation != Continuation.Active && content.StartsWith("[") && LineRules.IsBlockAttributes(content))
            {
                if (!TryAttributesInItem(reader, line, sibling, Add))
                {
                    break;
                }
            }
            else if (continuation == Continuation.Active && !content.IsEmpty)
            {
                if (Chars.IsBlank(content[0]))
                {
                    reader.Position--;
                    AddIndented(reader, kind, sibling, Add);
                    continuation = Continuation.Inactive;
                }
                else if (LineRules.IsBlockTitle(content)
                    || (content[0] == '[' && LineRules.IsBlockAttributes(content))
                    || (content[0] == ':' && DocumentAttributes.TryEntry(content, out _, out _)))
                {
                    Add(line);
                }
                else
                {
                    Note(content);
                    Add(line);
                    continuation = Continuation.Inactive;
                }
            }
            else if (last is { IsEmpty: true })
            {
                if (content.IsEmpty)
                {
                    reader.SkipBlank();
                    if (!reader.HasMore)
                    {
                        break;
                    }

                    line = reader.Read();
                    content = reader.Content(line);
                    if (IsSibling(content, kind, sibling))
                    {
                        reader.Position--;
                        break;
                    }
                }

                if (content is "+")
                {
                    detached = buffer.Count;
                    Add(line with { IsContinuation = true });
                }
                else if (hasText)
                {
                    if (LineRules.Unordered(content) is not null || LineRules.Ordered(content) is not null
                        || LineRules.Description(content, null) is not null)
                    {
                        Note(content);
                        Add(line);
                    }
                    else if (content.Length > 0 && Chars.IsBlank(content[0]))
                    {
                        reader.Position--;
                        AddIndented(reader, kind, sibling, Add);
                    }
                    else
                    {
                        reader.Position--;
                        break;
                    }
                }
                else
                {
                    if (!nested && buffer.Count > 0)
                    {
                        buffer.RemoveAt(buffer.Count - 1);
                    }

                    Add(line);
                    hasText = true;
                }
            }
            else if (line.IsContinuation)
            {
                hasText = true;
                Add(line);
            }
            else
            {
                hasText |= !content.IsEmpty;
                Note(content);
                Add(line);
            }
        }

        if (detached >= 0 && detached < buffer.Count)
        {
            buffer[detached] = buffer[detached] with { End = buffer[detached].Start };
        }

        TrimItem(reader, buffer);
        return buffer;
    }

    /// <summary>
    /// Takes the empty lines and a last continuation off the end of an item. Conditionals at the end are given back to the
    /// reader, so that they are raw lines after the item and not in it.
    /// </summary>
    private static void TrimItem(LineReader reader, List<Line> buffer)
    {
        while (buffer.Count > 0)
        {
            Line line = buffer[^1];
            bool givenBack = reader.Position > 0 && reader.PeekAt(-1) == line;
            if (givenBack && LineRules.IsConditional(reader.Content(line)))
            {
                reader.Position--;
            }
            else if (line.IsContinuation)
            {
                buffer.RemoveAt(buffer.Count - 1);
                break;
            }
            else if (!line.IsEmpty)
            {
                break;
            }
            else if (givenBack)
            {
                reader.Position--;
            }

            buffer.RemoveAt(buffer.Count - 1);
        }
    }

    /// <summary>
    /// Attribute lines in the item of a description list belong to it when a nested list follows them; otherwise the item ends
    /// before them, and the result is false.
    /// </summary>
    private static bool TryAttributesInItem(LineReader reader, Line first, string sibling, Action<Line> add)
    {
        var attributes = new List<Line> { first };
        while (reader.HasMore)
        {
            ReadOnlySpan<char> next = reader.Content(reader.Peek());
            if (LineRules.Delimiter(next) is null)
            {
                if (next.IsEmpty || (next[0] == '[' && LineRules.IsBlockAttributes(next)))
                {
                    attributes.Add(reader.Read());
                    continue;
                }

                if (LineRules.ListItem(next) is not null && !IsSibling(next, ListKind.Description, sibling))
                {
                    attributes.ForEach(add);
                    return true;
                }
            }

            reader.Position -= attributes.Count;
            return false;
        }

        return true;
    }

    /// <summary>An indented paragraph in an item, up to an empty line or a continuation.</summary>
    private static void AddIndented(LineReader reader, ListKind kind, string sibling, Action<Line> add)
    {
        add(reader.Read());
        while (reader.HasMore)
        {
            ReadOnlySpan<char> content = reader.Content(reader.Peek());
            if (content.IsEmpty || content is "+" || (kind == ListKind.Description && IsSibling(content, kind, sibling)))
            {
                return;
            }

            add(reader.Read());
        }
    }
}
