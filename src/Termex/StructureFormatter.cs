using System.Text;
using Shared.Tui;

namespace Termex;

/// <summary>The kinds of text that <see cref="StructureFormatter"/> indents.</summary>
internal enum StructureKind
{
    Json,
    Xml,
}

/// <summary>A formatted text, or why there is none.</summary>
/// <param name="Text">The formatted text, or null.</param>
/// <param name="Map">The offsets of the source and the formatted text, or null.</param>
/// <param name="Error">Why the text cannot be formatted, with its line and column in the source, or null.</param>
internal sealed record FormatResult(string? Text, OffsetMap? Map, string? Error);

/// <summary>
/// Indents JSON and XML for reading. Only whitespace between tokens changes: every other character is copied as it is and in order, so values,
/// escapes, comments and quotes stay as written. The scanners accept a text that is cut at its end, and do not recurse, so that any depth of
/// nesting is safe.
/// </summary>
internal static class StructureFormatter
{
    /// <summary>The longest formatted text. Deep nesting makes the indentation grow with the square of the depth.</summary>
    internal const int MaxLength = 8_000_000;

    // The most characters of a name of the file that a message holds.
    private const int MaxName = 40;

    /// <summary>The kind of a file by the language it is coloured with, or null when it is neither JSON nor XML.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="text">The text of the file.</param>
    /// <param name="choice">The language chosen for the file, or null for the detected one.</param>
    internal static StructureKind? KindOf(string path, string text, string? choice) => (choice ?? SyntaxHighlighting.Detect(path, text).Id) switch
    {
        "json" => StructureKind.Json,
        "xml" => StructureKind.Xml,
        _ => null,
    };

    /// <summary>Formats a text with an indentation of two spaces and <c>\n</c> line breaks.</summary>
    /// <param name="source">The text.</param>
    /// <param name="kind">What the text is.</param>
    /// <param name="cut">Whether the text is the start of a longer one. Then what is unfinished at its end is no error.</param>
    internal static FormatResult Format(string source, StructureKind kind, bool cut)
    {
        ArgumentNullException.ThrowIfNull(source);
        var output = new Output(source);
        try
        {
            if (kind == StructureKind.Json) Json(source, cut, output);
            else Xml(source, cut, output);

            // The break that ends the last line is kept, so that the line count of a formatted file does not change.
            if (source.EndsWith('\n')) output.FinalBreak();
            return new FormatResult(output.Text, output.Map(), null);
        }
        catch (Failure failure)
        {
            (int line, int column) = TextPlaces.PlaceOf(source, failure.Offset);
            return new FormatResult(null, null, TextWidth.Clean($"{failure.Message} (line {line}, column {column + 1})"));
        }
    }

    private enum Last
    {
        None,
        Open,
        Value,
        Comma,
        Colon,
    }

    private enum Pending
    {
        None,
        Space,
        Line,
    }

    private static bool IsJsonSpace(char c) => char.IsWhiteSpace(c) || c == '\uFEFF';

    private static bool StartsComment(string source, int at) => source[at] == '/' && at + 1 < source.Length && source[at + 1] is '/' or '*';

    private static void Json(string source, bool cut, Output output)
    {
        // The offsets of the brackets that are open.
        var open = new Stack<int>();
        Last last = Last.None;
        Pending pending = Pending.None;
        bool afterLineComment = false;
        bool named = false;
        int colon = 0;
        int at = 0;
        bool newLine = false;
        while (at < source.Length)
        {
            char c = source[at];
            if (IsJsonSpace(c))
            {
                newLine |= c == '\n';
                at++;
                continue;
            }

            if (StartsComment(source, at))
            {
                bool line = source[at + 1] == '/';
                int end = line ? source.IndexOf('\n', at) : source.IndexOf("*/", at + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    if (!line && !cut) throw new Failure(at, "the comment is not closed");
                    end = source.Length;
                }
                else if (!line)
                {
                    end += 2;
                }
                else if (source[end - 1] == '\r')
                {
                    end--;
                }

                // A comment stays on the line of the token before it, or keeps a line of its own.
                if (output.IsEmpty) { }
                else if (newLine || afterLineComment) output.Break(open.Count);
                else output.Space();
                bool ownLine = newLine || output.IsEmpty;
                output.Copy(at, end);
                if (ownLine || line) pending = Pending.Line;
                else if (pending == Pending.None) pending = Pending.Space;
                if (last == Last.Open) last = Last.None;
                afterLineComment = line;
                newLine = false;
                at = end;
                continue;
            }

            newLine = false;
            if (c is ',' or ':')
            {
                bool inObject = open.Count > 0 && source[open.Peek()] == '{';
                bool placed = last == Last.Value && (c == ',' ? open.Count > 0 : inObject && !named);
                if (!placed) throw new Failure(at, $"a '{c}' is out of place");

                if (afterLineComment) output.Break(open.Count);
                output.Copy(at, at + 1);
                afterLineComment = false;
                named = c == ':';
                if (named) colon = at;
                last = c == ',' ? Last.Comma : Last.Colon;
                pending = c == ',' ? Pending.Line : Pending.Space;
                at++;
                continue;
            }

            if (c is '}' or ']')
            {
                if (open.Count == 0) throw new Failure(at, $"'{c}' has no '{(c == '}' ? '{' : '[')}'");
                char opener = source[open.Peek()];
                if (opener != (c == '}' ? '{' : '[')) throw new Failure(at, $"'{c}' does not match '{opener}'");
                if (last == Last.Colon) throw new Failure(colon, "a value is missing after ':'");
                open.Pop();
                if (last != Last.Open || afterLineComment) output.Break(open.Count);
                output.Copy(at, at + 1);
                afterLineComment = false;
                named = false;
                last = Last.Value;
                pending = Pending.Line;
                at++;
                continue;
            }

            // A value: a bracket that opens, a string or a word.
            if (afterLineComment || pending == Pending.Line) output.Break(open.Count);
            else if (pending == Pending.Space) output.Space();
            afterLineComment = false;
            if (last == Last.Value) named = false;
            if (c is '{' or '[')
            {
                output.Copy(at, at + 1);
                open.Push(at);
                named = false;
                last = Last.Open;
                pending = Pending.Line;
                at++;
                continue;
            }

            int valueEnd = c is '"' or '\'' ? StringEnd(source, at, cut) : WordEnd(source, at);
            output.Copy(at, valueEnd);
            last = Last.Value;
            pending = Pending.Line;
            at = valueEnd;
        }

        if (open.Count > 0 && !cut) throw new Failure(open.Peek(), $"'{source[open.Peek()]}' is not closed");
    }

    private static int StringEnd(string source, int start, bool cut)
    {
        char quote = source[start];
        int at = start + 1;
        while (at < source.Length)
        {
            char c = source[at];
            if (c == quote) return at + 1;
            if (c == '\n') break;
            if (c == '\\')
            {
                // A backslash before a line break continues the string.
                at += at + 2 < source.Length && source[at + 1] == '\r' && source[at + 2] == '\n' ? 3 : 2;
                continue;
            }

            at++;
        }

        if (cut && at >= source.Length) return source.Length;
        throw new Failure(start, "the string is not closed");
    }

    private static int WordEnd(string source, int start)
    {
        int at = start + 1;
        while (at < source.Length && !IsJsonSpace(source[at]) && source[at] is not ('{' or '}' or '[' or ']' or ':' or ',' or '"' or '\'')
            && !StartsComment(source, at))
        {
            at++;
        }

        return at;
    }

    private enum XmlKind
    {
        Text,
        StartTag,
        EmptyTag,
        EndTag,
        CData,
        Markup,

        // A construct that the end of a cut text leaves unfinished.
        Unfinished,
    }

    private sealed class XmlToken(XmlKind kind, int start, int end)
    {
        public XmlKind Kind { get; } = kind;
        public int Start { get; } = start;
        public int End { get; } = end;

        // Of a start tag: the index of its end tag, or -1; whether its content is text or mixed or preserved; and whether it has children.
        public int Close { get; set; } = -1;
        public bool Verbatim { get; set; }
        public bool HasChildren { get; set; }
    }

    private static bool IsXmlSpace(char c) => c is ' ' or '\t' or '\r' or '\n';

    private static bool IsBlank(string source, int start, int end) => !source.AsSpan(start, end - start).ContainsAnyExcept(" \t\r\n");

    private static void Xml(string source, bool cut, Output output)
    {
        List<XmlToken> tokens = XmlTokens(source, cut);
        int depth = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            XmlToken token = tokens[i];
            if (token.Kind == XmlKind.Text)
            {
                // Text is only met here when it is whitespace between elements: other text makes its element verbatim.
                continue;
            }

            bool closing = token.Kind == XmlKind.EndTag
                || token.Kind == XmlKind.Unfinished && source.AsSpan(token.Start).StartsWith("</", StringComparison.Ordinal);
            if (closing) depth = Math.Max(0, depth - 1);
            if (!output.IsEmpty) output.Break(depth);
            if (token.Kind != XmlKind.StartTag)
            {
                output.Copy(token.Start, token.End);
                continue;
            }

            if (token.Verbatim || !token.HasChildren)
            {
                if (token.Close < 0)
                {
                    output.Copy(token.Start, source.Length);
                    return;
                }

                output.Copy(token.Start, tokens[token.Close].End);
                i = token.Close;
                continue;
            }

            output.Copy(token.Start, token.End);
            depth++;
        }
    }

    // The tokens of an XML text, with what each start tag's element holds. The errors of the structure are found here.
    private static List<XmlToken> XmlTokens(string source, bool cut)
    {
        var tokens = new List<XmlToken>();
        var open = new Stack<(XmlToken Token, string Name)>();
        int at = 0;
        while (at < source.Length)
        {
            XmlToken token = XmlTokenAt(source, at, cut);
            XmlToken? parent = open.Count > 0 ? open.Peek().Token : null;
            switch (token.Kind)
            {
                case XmlKind.Text:
                case XmlKind.CData:
                    if (token.Kind == XmlKind.Text && IsBlank(source, token.Start, token.End)) break;
                    if (parent is null) throw new Failure(FirstNonSpace(source, token.Start), "there is text outside the root element");
                    parent.Verbatim = true;
                    break;
                case XmlKind.EndTag:
                    string closed = NameAt(source, token.Start + 2);
                    if (parent is null) throw new Failure(token.Start, $"the end tag </{Shown(closed)}> has no start tag");
                    (XmlToken start, string name) = open.Pop();
                    if (name != closed) throw new Failure(token.Start, $"the end tag </{Shown(closed)}> does not match <{Shown(name)}>");
                    start.Close = tokens.Count;
                    break;
                case XmlKind.Unfinished:
                    if (parent is null) break;
                    ReadOnlySpan<char> rest = source.AsSpan(token.Start);
                    if (rest.StartsWith("<![", StringComparison.Ordinal)) parent.Verbatim = true;
                    else if (!rest.StartsWith("</", StringComparison.Ordinal)) parent.HasChildren = true;
                    break;
                default:
                    if (parent is not null) parent.HasChildren = true;
                    if (token.Kind == XmlKind.StartTag)
                    {
                        token.Verbatim = PreservesSpace(source, token.Start, token.End);
                        open.Push((token, NameAt(source, token.Start + 1)));
                    }

                    break;
            }

            tokens.Add(token);
            at = token.End;
        }

        if (open.Count > 0 && !cut) throw new Failure(open.Peek().Token.Start, $"<{Shown(open.Peek().Name)}> is not closed");
        return tokens;
    }

    private static XmlToken XmlTokenAt(string source, int at, bool cut)
    {
        if (source[at] != '<')
        {
            int next = source.IndexOf('<', at);
            return new XmlToken(XmlKind.Text, at, next < 0 ? source.Length : next);
        }

        ReadOnlySpan<char> rest = source.AsSpan(at);
        if (rest.StartsWith("<!--", StringComparison.Ordinal)) return Until(source, at, 4, "-->", XmlKind.Markup, "comment", cut);
        if (rest.StartsWith("<![CDATA[", StringComparison.Ordinal)) return Until(source, at, 9, "]]>", XmlKind.CData, "CDATA section", cut);
        if (rest.StartsWith("<?", StringComparison.Ordinal)) return Until(source, at, 2, "?>", XmlKind.Markup, "processing instruction", cut);
        if (rest.StartsWith("<!DOCTYPE", StringComparison.Ordinal))
        {
            int end = DoctypeEnd(source, at);
            return end >= 0 ? new XmlToken(XmlKind.Markup, at, end) : Unfinished(source, at, "DOCTYPE", cut);
        }

        // The start of one of the constructs above that the cut leaves too short to be told apart.
        if (cut && ("<!--".AsSpan().StartsWith(rest) || "<![CDATA[".AsSpan().StartsWith(rest) || "<!DOCTYPE".AsSpan().StartsWith(rest)
            || rest.SequenceEqual("</")))
        {
            return new XmlToken(XmlKind.Unfinished, at, source.Length);
        }

        bool endTag = rest.Length > 1 && rest[1] == '/';
        int name = at + (endTag ? 2 : 1);
        if (name >= source.Length || IsXmlSpace(source[name]) || source[name] is '!' or '<' or '>' or '/' or '=' or '"' or '\'')
        {
            throw new Failure(at, "a '<' starts no tag");
        }

        int quoteEnd = name;
        while (quoteEnd < source.Length)
        {
            char c = source[quoteEnd];
            if (c == '>')
            {
                XmlKind kind = endTag ? XmlKind.EndTag : source[quoteEnd - 1] == '/' ? XmlKind.EmptyTag : XmlKind.StartTag;
                return new XmlToken(kind, at, quoteEnd + 1);
            }

            if (c == '<') throw new Failure(at, "the tag is not closed");
            if (c is '"' or '\'')
            {
                int quote = source.IndexOf(c, quoteEnd + 1);
                if (quote < 0) break;
                quoteEnd = quote;
            }

            quoteEnd++;
        }

        return Unfinished(source, at, "tag", cut);
    }

    private static XmlToken Until(string source, int at, int skip, string terminator, XmlKind kind, string what, bool cut)
    {
        int end = source.IndexOf(terminator, at + skip, StringComparison.Ordinal);
        if (end >= 0) return new XmlToken(kind, at, end + terminator.Length);
        return Unfinished(source, at, what, cut);
    }

    private static XmlToken Unfinished(string source, int at, string what, bool cut) =>
        cut ? new XmlToken(XmlKind.Unfinished, at, source.Length) : throw new Failure(at, $"the {what} is not closed");

    // The offset after the '>' that ends a DOCTYPE, which may have an internal subset in brackets, or -1.
    private static int DoctypeEnd(string source, int start)
    {
        int brackets = 0;
        for (int at = start + 2; at < source.Length; at++)
        {
            char c = source[at];
            if (c is '"' or '\'')
            {
                at = source.IndexOf(c, at + 1);
                if (at < 0) return -1;
            }
            else if (source.AsSpan(at).StartsWith("<!--", StringComparison.Ordinal))
            {
                int end = source.IndexOf("-->", at + 4, StringComparison.Ordinal);
                if (end < 0) return -1;
                at = end + 2;
            }
            else if (c == '[') brackets++;
            else if (c == ']') brackets--;
            else if (c == '>' && brackets <= 0) return at + 1;
        }

        return -1;
    }

    private static string NameAt(string source, int start)
    {
        int at = start;
        while (at < source.Length && !IsXmlSpace(source[at]) && source[at] is not ('/' or '>')) at++;
        return source[start..at];
    }

    // Whether a start tag has xml:space="preserve". The attributes are walked, so that the text of another one's value is not taken for it.
    private static bool PreservesSpace(string source, int start, int end)
    {
        int at = start + 1 + NameAt(source, start + 1).Length;
        while (at < end)
        {
            int equals = source.IndexOf('=', at, end - at);
            if (equals < 0) return false;
            ReadOnlySpan<char> name = source.AsSpan(at, equals - at).Trim();
            int quote = equals + 1;
            while (quote < end && IsXmlSpace(source[quote])) quote++;
            if (quote >= end || source[quote] is not ('"' or '\'')) return false;
            int close = source.IndexOf(source[quote], quote + 1, end - quote - 1);
            if (close < 0) return false;
            if (name is "xml:space") return source.AsSpan(quote + 1, close - quote - 1) is "preserve";
            at = close + 1;
        }

        return false;
    }

    private static int FirstNonSpace(string source, int at)
    {
        while (at < source.Length - 1 && IsXmlSpace(source[at])) at++;
        return at;
    }

    private static string Shown(string name) => name.Length <= MaxName ? name : name[..MaxName] + "…";

    // A reason the text cannot be formatted, at an offset of the source.
    private sealed class Failure(int offset, string reason) : Exception(reason)
    {
        public int Offset { get; } = offset;
    }

    // The formatted text as it is written, with the runs copied from the source.
    private sealed class Output(string source)
    {
        private readonly StringBuilder _text = new(source.Length + 16);
        private readonly List<CopiedRun> _runs = [];

        public bool IsEmpty => _text.Length == 0;

        public string Text => _text.ToString();

        public OffsetMap Map() => new(_runs, source.Length, _text.Length);

        public void Copy(int start, int end)
        {
            int length = end - start;
            if (length <= 0) return;
            Reserve(start, length);
            if (_runs.Count > 0 && _runs[^1] is var last && last.Source + last.Length == start && last.Formatted + last.Length == _text.Length)
            {
                _runs[^1] = last with { Length = last.Length + length };
            }
            else
            {
                _runs.Add(new CopiedRun(start, _text.Length, length));
            }

            _text.Append(source, start, length);
        }

        public void Space() => _text.Append(' ');

        public void Break(int depth)
        {
            Reserve(_runs.Count > 0 ? _runs[^1].Source + _runs[^1].Length : 0, 1 + (2L * depth));
            _text.Append('\n').Append(' ', 2 * depth);
        }

        // A cut text can end in a construct that holds the break already.
        public void FinalBreak()
        {
            if (_text.Length > 0 && _text[^1] != '\n') _text.Append('\n');
        }

        private void Reserve(int offset, long length)
        {
            if (_text.Length + length > MaxLength) throw new Failure(offset, "it is nested too deeply to be indented");
        }
    }
}
