using System.Text;
using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The text of a line row in a content search, as it is drawn after the line number: its control characters shown as visible marks, and the
/// text cut to the width so that the first match is on the screen. The matches are kept with their places in the text.
/// </summary>
internal static class ContentLineLayout
{
    // The mark for a control character that is not a tab, and the ellipsis for a cut.
    private const char ControlMark = '·';
    private const string Ellipsis = "…";

    /// <summary>
    /// The text with each tab as one space and each other control character as <c>·</c>. Each replacement is one UTF-16 unit, as the character it
    /// stands for, so the matches of the line still point at their characters.
    /// </summary>
    /// <param name="text">The line's text.</param>
    public static string Printable(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.All(c => !char.IsControl(c)))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            builder.Append(char.IsControl(c) ? (c == '\t' ? ' ' : ControlMark) : c);
        }

        return builder.ToString();
    }

    /// <summary>
    /// The pieces of a line that fit in <paramref name="width"/> columns, each with whether it is a match. When the first match would start beyond
    /// two thirds of the width, the start of the text is cut away and an ellipsis put in its place, so that the first match starts at about a third
    /// of the width. A text that is still too wide is cut at the end with an ellipsis. The pieces are not padded.
    /// </summary>
    /// <param name="line">The line whose text is laid out.</param>
    /// <param name="width">The width available, in columns.</param>
    public static List<(string Text, bool Matched)> Pieces(ContentLine line, int width)
    {
        ArgumentNullException.ThrowIfNull(line);

        var pieces = new List<(string Text, bool Matched)>();
        if (width <= 0)
        {
            return pieces;
        }

        string text = Printable(line.Text);
        var cells = new List<(string Text, int Columns, bool Matched)>();
        foreach ((int offset, int length, int columns) in TextWidth.Graphemes(text))
        {
            bool matched = line.Matches.Any(match => offset < match.End && match.Start < offset + length);
            cells.Add((text.Substring(offset, length), columns, matched));
        }

        int first = cells.FindIndex(cell => cell.Matched);
        int start = 0;
        int lead = 0;
        if (first >= 0)
        {
            int before = cells.Take(first).Sum(cell => cell.Columns);
            if (before * 3 > width * 2)
            {
                // The columns to drop put the first match at about a third of the width, after the ellipsis.
                int drop = before + 1 - width / 3;
                int dropped = 0;
                while (dropped < drop && start < cells.Count)
                {
                    dropped += cells[start].Columns;
                    start++;
                }

                lead = 1;
            }
        }

        int room = width - lead;
        bool cut = cells.Skip(start).Sum(cell => cell.Columns) > room;
        int limit = cut ? room - 1 : room;
        if (lead > 0)
        {
            AddPiece(pieces, Ellipsis, false);
        }

        int used = 0;
        for (int i = start; i < cells.Count && used + cells[i].Columns <= limit; i++)
        {
            used += cells[i].Columns;
            AddPiece(pieces, cells[i].Text, cells[i].Matched);
        }

        if (cut)
        {
            AddPiece(pieces, Ellipsis, false);
        }

        return pieces;
    }

    // Adds a piece, joined with the one before when both are matches or both are not.
    private static void AddPiece(List<(string Text, bool Matched)> pieces, string text, bool matched)
    {
        if (pieces.Count > 0 && pieces[^1].Matched == matched)
        {
            pieces[^1] = (pieces[^1].Text + text, matched);
            return;
        }

        pieces.Add((text, matched));
    }
}
