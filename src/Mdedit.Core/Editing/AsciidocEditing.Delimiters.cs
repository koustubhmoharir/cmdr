using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

// Delimiter lines of blocks and tables, and the lines beside them.
public static partial class AsciidocEditing
{
    /// <summary>
    /// Whether the line after an offset's line can underline it as a title: only <see cref="Replace"/> keeps the two apart.
    /// </summary>
    public static bool IsAboveUnderline(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);
        int end = text.IndexOf('\n', at);
        return end >= 0 && UnderlineLine.IsMatch(text, end + 1);
    }

    private static readonly Regex UnderlineLine = new(@"\G(?<line>-{4,}|={4,}|\+{4,})(?=\r|\n|\z)");

    private static readonly Regex OnlyLineOfABlock = new(@"\G(?<open>_{4,}|={4,}|\*{4,})\r?\n(?<inside>(?:\{empty\})?)\r?\n\k<open>(?=\r|\n|\z)");

    /// <summary>The lines that open or close a delimited block, a table's apart.</summary>
    internal const string BlockDelimiters = @"-{4,}|\.{4,}|={4,}|_{4,}|\*{4,}|\+{4,}|/{4,}|--";

    // A delimiter line, of a block or a table.
    private static readonly Regex DelimiterLine = new(@"^(?:" + BlockDelimiters + @"|\|===)[ \t]*\r?$", RegexOptions.Multiline);

    /// <summary>
    /// Whether replacing a range would take a delimited block or table apart: it takes a part of a delimiter line, or joins one
    /// to other text, and does not take the whole block.
    /// </summary>
    public static bool BreaksDelimiters(FormatSource source, int start, int end, string typed)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(typed);
        string text = source.Text;
        bool joins = typed.Length > 0 && !typed.EndsWith('\n');
        // Whether the lines on either side of a delimiter line stay apart from it.
        bool Spares(int from, int to) =>
            end < from || end == from && !joins && (start == 0 || text[start - 1] == '\n') ||
            start > to || start == to && (typed.Length == 0 || typed[0] == '\n') && (end == text.Length || text[end] is '\r' or '\n');
        return Delimited(source).Any(block => !(start <= block.Start && end >= block.End) &&
            block.Lines.Any(line => !Spares(line.Item1, line.Item2)));
    }

    // The delimited blocks and tables, each with its delimiter lines: two of them, or one where it is not closed.
    private static List<(int Start, int End, (int From, int To)[] Lines)> Delimited(FormatSource source)
    {
        string text = source.Text;
        HashSet<int>? shown = null;
        var open = new Stack<(string Mark, int Start, int End)>();
        var blocks = new List<(int Start, int End, (int From, int To)[] Lines)>();
        for (int line = 0; line < text.Length;)
        {
            int next = text.IndexOf('\n', line), stop = next < 0 ? text.Length : next;
            if (stop > line && text[stop - 1] == '\r') stop--;
            var match = "-.=_*+/|".Contains(text[line]) ? DelimiterLine.Match(text[line..stop]) : null;
            // A line that shows its text, as one of a listing, is no delimiter.
            if (match is { Success: true } && !(shown ??= [.. Characters(source).Select(c => c.At)]).Contains(line))
            {
                string mark = match.Value.TrimEnd();
                if (open.Count > 0 && open.Peek().Mark == mark)
                {
                    var first = open.Pop();
                    blocks.Add((first.Start, stop, [(first.Start, first.End), (line, stop)]));
                }
                else open.Push((mark, line, stop));
            }
            if (next < 0) break;
            line = next + 1;
        }
        foreach (var (_, from, to) in open) blocks.Add((from, text.Length, [(from, to)]));

        return blocks;
    }

    /// <summary>Whether an offset is at the end of a delimiter line that nothing closes, as while a block's marks are typed.</summary>
    internal static bool EndsOpenDelimiter(FormatSource source, int at) =>
        Delimited(source).Any(block => block.Lines is [var line] && line.To == at);

    // Text typed on the delimiter that closes a block goes to the end of what the block holds, so that the delimiter stays one.
    private static (string Text, int At, string Before)? InsideClosing(FormatSource source, int at)
    {
        string text = source.Text;
        int line = LineStart(text, at), next = text.IndexOf('\n', at);
        if (!DelimiterLine.IsMatch(text[line..(next < 0 ? text.Length : next)])) return null;
        foreach (var block in Delimited(source))
        {
            if (block.Lines is not [var first, var last] || last.From != line) continue;
            string newline = LineEnding.Of(text);
            int end = line - (line >= 2 && text[line - 2] == '\r' ? 2 : 1);
            // An empty block gets a line of its own.
            return end > first.To ? (text, end, "") : (text.Insert(line, newline), line, newline);
        }
        return null;
    }

    // A {empty} that is the only line of a delimited block.
    private static int? BlockPlaceholderAt(string text, int at)
    {
        int line = LineStart(text, at);
        var only = OnlyLineOfABlock.Match(text, LineStart(text, Math.Max(0, line - 1)));
        return only.Success && only.Groups["inside"].Index == line && only.Groups["inside"].Length > 0 ? line : null;
    }
}
