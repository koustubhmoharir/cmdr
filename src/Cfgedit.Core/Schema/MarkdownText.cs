using System.Text;
using System.Text.RegularExpressions;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Turns the Markdown of a schema's <c>markdownDescription</c> and <c>markdownEnumDescriptions</c> into plain text that keeps its structure. It is
/// a small, pure converter (no Markdown library): headings become their text; emphasis markers (<c>**b**</c>, <c>__b__</c>, <c>*i*</c>,
/// <c>_i_</c>) are dropped; code spans keep their backticks; fenced code blocks become indented lines; a link <c>[text](url)</c> becomes
/// <c>text (url)</c> and an autolink <c>&lt;url&gt;</c> becomes the url; list items keep <c>- </c> and <c>1. </c>; paragraphs are separated by one
/// blank line. HTML is left as written.
/// </summary>
public static class MarkdownText
{
    private const string CodeIndent = "    ";

    private static readonly Regex AtxHeading = new(@"^ {0,3}(#{1,6})(?:[ \t]+(.*?))?[ \t]*$", RegexOptions.CultureInvariant);
    private static readonly Regex ClosingHashes = new(@"(^|[ \t]+)#+$", RegexOptions.CultureInvariant);
    private static readonly Regex FenceOpen = new(@"^ {0,3}(`{3,}|~{3,})", RegexOptions.CultureInvariant);
    private static readonly Regex SetextUnderline = new(@"^ {0,3}(=+|-+)[ \t]*$", RegexOptions.CultureInvariant);
    private static readonly Regex ThematicBreak = new(@"^ {0,3}([-*_])([ \t]*\1){2,}[ \t]*$", RegexOptions.CultureInvariant);
    private static readonly Regex ListItem = new(@"^([ \t]*)([-*+]|\d{1,9}[.)])[ \t]+(.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex CodeSpan = new(@"(?<!`)(`+)(?!`)(.+?)(?<!`)\1(?!`)", RegexOptions.CultureInvariant);
    private static readonly Regex Link = new(@"(!?)\[([^\]]*)\]\(\s*<?([^)\s>]*)>?(?:\s+""[^""]*"")?\s*\)", RegexOptions.CultureInvariant);
    private static readonly Regex Autolink = new(@"<((?:[A-Za-z][A-Za-z0-9+.\-]{1,31}):[^\s<>]*)>", RegexOptions.CultureInvariant);
    private static readonly Regex StrongStar = new(@"\*\*(?=\S)(.+?)(?<=\S)\*\*", RegexOptions.CultureInvariant);
    private static readonly Regex StrongUnderscore = new(@"(?<![\p{L}\p{N}_])__(?=\S)(.+?)(?<=\S)__(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant);
    private static readonly Regex EmphasisStar = new(@"\*(?=\S)(.+?)(?<=\S)\*", RegexOptions.CultureInvariant);
    private static readonly Regex EmphasisUnderscore = new(@"(?<![\p{L}\p{N}_])_(?=\S)(.+?)(?<=\S)_(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant);
    private static readonly Regex Escape = new(@"\\([!-/:-@\[-`{-~])", RegexOptions.CultureInvariant);

    private enum BlockKind
    {
        Paragraph,
        Heading,
        Item,
        Code,
    }

    private sealed class Block
    {
        public Block(BlockKind kind, string text, string prefix = "")
        {
            Kind = kind;
            Text = text;
            Prefix = prefix;
        }

        public BlockKind Kind { get; set; }

        // The inline Markdown of a paragraph, heading or item; the final text of a code block.
        public string Text { get; set; }

        // For an item: its indentation and marker ("- ", "  1. "), kept as written, bullets as "- ".
        public string Prefix { get; }
    }

    /// <summary>Converts Markdown to plain text. An empty input gives an empty result.</summary>
    /// <param name="markdown">The Markdown text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="markdown"/> is null.</exception>
    public static string ToPlain(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var blocks = new List<Block>();
        Block? open = null;

        void Flush()
        {
            if (open is not null)
            {
                blocks.Add(open);
                open = null;
            }
        }

        int index = 0;
        while (index < lines.Length)
        {
            string line = lines[index];
            Match fence = FenceOpen.Match(line);
            if (fence.Success)
            {
                Flush();
                string marker = fence.Groups[1].Value;
                index++;
                var code = new List<string>();
                while (index < lines.Length && !IsClosingFence(lines[index], marker))
                {
                    code.Add(lines[index]);
                    index++;
                }

                index++;
                if (code.Count > 0)
                {
                    blocks.Add(new Block(BlockKind.Code, string.Join('\n', code.Select(text => text.Length == 0 ? text : CodeIndent + text))));
                }

                continue;
            }

            if (line.Trim().Length == 0)
            {
                Flush();
            }
            else if (open is { Kind: BlockKind.Paragraph } && SetextUnderline.IsMatch(line))
            {
                open.Kind = BlockKind.Heading;
                Flush();
            }
            else if (ThematicBreak.IsMatch(line))
            {
                Flush();
            }
            else if (AtxHeading.Match(line) is { Success: true } heading)
            {
                Flush();
                blocks.Add(new Block(BlockKind.Heading, ClosingHashes.Replace(heading.Groups[2].Value.Trim(), string.Empty).Trim()));
            }
            else if (ListItem.Match(line) is { Success: true } item)
            {
                Flush();
                string bullet = char.IsDigit(item.Groups[2].Value[0])
                    ? item.Groups[2].Value[..^1] + "."
                    : "-";
                open = new Block(BlockKind.Item, item.Groups[3].Value, item.Groups[1].Value + bullet + " ");
            }
            else if (open is not null)
            {
                open.Text += " " + line.Trim();
            }
            else
            {
                open = new Block(BlockKind.Paragraph, line.Trim());
            }

            index++;
        }

        Flush();
        var result = new StringBuilder();
        for (int block = 0; block < blocks.Count; block++)
        {
            if (block > 0)
            {
                result.Append(blocks[block - 1].Kind == BlockKind.Item && blocks[block].Kind == BlockKind.Item ? "\n" : "\n\n");
            }

            result.Append(Render(blocks[block]));
        }

        return result.ToString();
    }

    private static string Render(Block block) => block.Kind switch
    {
        BlockKind.Code => block.Text,
        BlockKind.Item => block.Prefix + Inline(block.Text),
        _ => Inline(block.Text),
    };

    // A closing fence: the same marker character, at least as long, and nothing but spaces after it.
    private static bool IsClosingFence(string line, string marker)
    {
        string unindented = line.TrimStart(' ');
        if (line.Length - unindented.Length > 3)
        {
            return false;
        }

        string fence = unindented.TrimEnd(' ', '\t');
        return fence.Length >= marker.Length && fence.All(character => character == marker[0]);
    }

    // The inline text of a block. Code spans are kept exactly as written; the rest is converted.
    private static string Inline(string text)
    {
        var result = new StringBuilder();
        int last = 0;
        foreach (Match span in CodeSpan.Matches(text))
        {
            result.Append(Plain(text[last..span.Index]));
            result.Append(span.Value);
            last = span.Index + span.Length;
        }

        result.Append(Plain(text[last..]));
        return result.ToString();
    }

    private static string Plain(string text)
    {
        string result = Link.Replace(text, LinkText);
        result = Autolink.Replace(result, match => match.Groups[1].Value);
        result = StrongStar.Replace(result, match => match.Groups[1].Value);
        result = StrongUnderscore.Replace(result, match => match.Groups[1].Value);
        result = EmphasisStar.Replace(result, match => match.Groups[1].Value);
        result = EmphasisUnderscore.Replace(result, match => match.Groups[1].Value);
        return Escape.Replace(result, match => match.Groups[1].Value);
    }

    // [text](url) becomes "text (url)"; an image keeps its alt text in the same form. An empty text or url leaves the other one alone.
    private static string LinkText(Match match)
    {
        string text = match.Groups[2].Value;
        string url = match.Groups[3].Value;
        if (url.Length == 0)
        {
            return text;
        }

        return text.Length == 0 ? url : text + " (" + url + ")";
    }
}
