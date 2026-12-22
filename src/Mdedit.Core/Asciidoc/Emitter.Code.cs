using System.Collections.Immutable;
using System.Globalization;
using Mdedit.Core.Render;
using Shared.Core;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Code blocks and includes. An include of an AsciiDoc file is a link; another file's content is shown where the directive
/// stands, inside a code block or as one of its own. Included text is not in the document: its cells are synthetic and their
/// run records the include line. Directives inside included content are not processed, and <c>tags</c> and <c>lines</c> are
/// not applied.
/// </summary>
internal sealed partial class Emitter
{
    /// <summary>The most characters of included files that one document shows.</summary>
    private const int MaxIncluded = 4 << 20;

    /// <summary>The substitutions that change what a code block shows.</summary>
    private const Substitutions Formatting =
        Substitutions.Quotes | Substitutions.Attributes | Substitutions.Replacements | Substitutions.Macros;

    private readonly IIncludeSource? _includes;
    private readonly Dictionary<string, IncludedFile?> _read = new(StringComparer.Ordinal);
    private int _included;

    /// <summary>The lines of an included file and the characters they take of the allowance.</summary>
    private sealed record IncludedFile(string[] Lines, int Length);

    private void Code(CodeNode node)
    {
        string? language = CodeLanguages.FirstWord(node.Language);
        Substitutions subs = BlockSubstitutions.Resolve(node.Subs, Substitutions.Verbatim);
        var runs = ImmutableArray.CreateBuilder<Run>(node.Lines.Count);
        _inlines.StartBlock();
        int from = 0;
        for (int index = 0; index <= node.Lines.Count; index++)
        {
            int targetLength = 0;
            if (index < node.Lines.Count
                && !LineRules.TryInclude(_text.AsSpan(node.Lines[index].Start, node.Lines[index].Length), out targetLength))
            {
                continue;
            }

            // The lines since the last directive, then the directive: it is read before the block's text is substituted.
            CodeLines(node, from, index, subs, runs);
            if (index < node.Lines.Count)
            {
                IncludeInCode(node, node.Lines[index], targetLength, runs);
            }

            from = index + 1;
        }

        ImmutableArray<Run> shown = subs.HasFlag(Substitutions.Callouts) ? NumberCallouts(node, runs.ToImmutable()) : runs.ToImmutable();
        AddCode(node, node.Start, node.End, shown, language, _inlines.Links, Relative(_inlines.Spans, node.Start));
    }

    /// <summary>The runs of the lines <c>[from, to)</c> of a code block: as written, unless its <c>subs</c> ask for more.</summary>
    private void CodeLines(CodeNode node, int from, int to, Substitutions subs, ImmutableArray<Run>.Builder runs)
    {
        var style = new CellStyle(StyleRole.CodeBlock);
        if ((subs & Formatting) == 0)
        {
            for (int index = from; index < to; index++)
            {
                runs.Add(RunBuilder.Line(_text, node.Lines[index].Start, node.Lines[index].End, style, node.Start));
            }

            return;
        }

        if (from >= to)
        {
            return;
        }

        List<Line> lines = node.Lines.GetRange(from, to - from);
        var options = new InlineOptions { Attributes = node.Attributes, Subs = subs, KeepIndent = true, HardBreaks = true };
        InlineText text = _inlines.Parse(lines, options);
        var shown = new List<Atom>(text.Count);
        for (int index = 0; index < text.Count; index++)
        {
            if (!text[index].IsHidden)
            {
                shown.Add(text[index]);
            }
        }

        int start = 0;
        int line = 0;
        for (int index = 0; index <= shown.Count; index++)
        {
            if (index < shown.Count && !(shown[index].Char == '\n' && shown[index].HardBreak))
            {
                continue;
            }

            var builder = new RunBuilder(node.Start);
            WriteLine(builder, shown, start, index, style);
            runs.Add(new Run(builder.Finish()[0].Cells, lines[Math.Min(line, lines.Count - 1)].Start - node.Start));
            start = index + 1;
            line++;
        }
    }

    private void IncludeInCode(CodeNode node, Line line, int targetLength, ImmutableArray<Run>.Builder runs)
    {
        var style = new CellStyle(StyleRole.CodeBlock);
        string target = node.Attributes.Substitute(_text.Substring(line.Start + 9, targetLength));

        // Content with no character has nowhere for the caret to rest, so the directive stays.
        if (!IsSource(target) && Read(target) is { } included && included.Any(text => text.Length > 0))
        {
            AddIncluded(runs, included, line.Start - node.Start);
            return;
        }

        Run written = RunBuilder.Line(_text, line.Start, line.End, style, node.Start);
        int link = _inlines.AddWrittenLink(target, line.Start, line.End);
        runs.Add(written with { Cells = written.Cells.Select(cell => cell with { LinkId = link }).ToImmutableArray() });
    }

    /// <summary>
    /// The runs with each callout <c>&lt;.&gt;</c> of the block's lines as its number, the digits standing where the dot is.
    /// </summary>
    private ImmutableArray<Run> NumberCallouts(CodeNode node, ImmutableArray<Run> runs)
    {
        var numbers = new Dictionary<int, string>();
        foreach (Line line in node.Lines)
        {
            ReadOnlySpan<char> content = _text.AsSpan(line.Start, line.Length);
            if (LineRules.TryInclude(content, out _))
            {
                continue;
            }

            foreach (int dot in AutomaticCallouts(content))
            {
                numbers[line.Start + dot - node.Start] = (numbers.Count + 1).ToString(CultureInfo.InvariantCulture);
            }
        }

        if (numbers.Count == 0)
        {
            return runs;
        }

        return runs.Select(run => run with
        {
            Cells = run.Cells.SelectMany(cell =>
                cell.Text == "." && cell.IsMapped && numbers.TryGetValue(cell.Offset, out string? number)
                    ? number.Select(digit => cell with { Text = digit.ToString() })
                    : [cell]).ToImmutableArray(),
        }).ToImmutableArray();
    }

    /// <summary>
    /// The places of the dots of the <c>&lt;.&gt;</c> and <c>&lt;!--.--&gt;</c> callouts of a line, in order. Callouts stand at the
    /// end of a line, a blank at most between two, and one after a backslash is text.
    /// </summary>
    private static List<int> AutomaticCallouts(ReadOnlySpan<char> line)
    {
        var dots = new List<int>();
        int end = line.TrimEnd().Length;
        while (end > 2 && line[end - 1] == '>')
        {
            bool comment = end > 6 && line[..(end - 1)].EndsWith("--");
            int last = end - (comment ? 4 : 2);
            int index = last;
            if (line[index] == '.')
            {
                index--;
            }
            else
            {
                while (index >= 0 && char.IsAsciiDigit(line[index]))
                {
                    index--;
                }
            }

            int open = comment ? index - 3 : index;
            if (index == last || open < 0 || !line[open..(index + 1)].SequenceEqual(comment ? "<!--" : "<"))
            {
                break;
            }

            bool escaped = open > 0 && line[open - 1] == '\\';
            if (!escaped && line[last] == '.')
            {
                dots.Add(last);
            }

            end = open - (escaped ? 1 : 0);
            end -= end > 0 && line[end - 1] == ' ' ? 1 : 0;
        }

        dots.Reverse();
        return dots;
    }

    private void AddCode(
        Node node,
        int start,
        int end,
        ImmutableArray<Run> runs,
        string? language,
        ImmutableArray<LinkInfo> links,
        ImmutableArray<InlineSpan> spans = default)
    {
        string? languageId = CodeLanguages.Normalize(language);
        Add(
            node,
            BlockKind.Code,
            start,
            end,
            CodeColoring.Apply(_colorizer, runs, languageId),
            language: language,
            languageId: languageId,
            spans: spans,
            links: links);
    }

    /// <summary>
    /// The runs of an included file's lines. The first cell of the first line that has one maps the include line, so that the
    /// caret can rest on it.
    /// </summary>
    private static void AddIncluded(ImmutableArray<Run>.Builder runs, string[] lines, int includeLine)
    {
        var style = new CellStyle(StyleRole.CodeBlock);
        bool mapped = includeLine < 0;
        foreach (string line in lines)
        {
            var builder = new RunBuilder(0);
            builder.AddSynthetic(line, style);
            ImmutableArray<Cell> cells = builder.Finish()[0].Cells;
            if (!mapped && !cells.IsEmpty)
            {
                cells = cells.SetItem(0, cells[0] with { Offset = includeLine });
                mapped = true;
            }

            runs.Add(new Run(cells, Math.Max(0, includeLine)) { IncludeOffset = Math.Max(0, includeLine) });
        }
    }

    /// <summary>
    /// The lines of an included file, or null when it is not shown. Once a file does not fit in what may still be shown, no
    /// more is read.
    /// </summary>
    private string[]? Read(string target)
    {
        if (!_read.TryGetValue(target, out IncludedFile? file))
        {
            if (_included >= MaxIncluded)
            {
                return null;
            }

            file = Load(target);
            _read[target] = file;
        }

        if (file is null || file.Length > MaxIncluded - _included)
        {
            return null;
        }

        _included += file.Length;
        return file.Lines;
    }

    /// <summary>Reads a file; null when there is none, or when it is too long, which uses up the allowance.</summary>
    private IncludedFile? Load(string target)
    {
        string? content = _includes?.Read(target);
        if (content is null)
        {
            return null;
        }

        content = content.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        content = content.EndsWith('\n') ? content[..^1] : content;

        // Each line counts one more than its characters, and it is not split before it is known to fit.
        if (content.Length + 1 > MaxIncluded - _included)
        {
            _included = MaxIncluded;
            return null;
        }

        return new IncludedFile(content.Split('\n'), content.Length + 1);
    }

    private static bool IsSource(string target) =>
        target.EndsWith(".adoc", StringComparison.OrdinalIgnoreCase)
        || target.EndsWith(".asciidoc", StringComparison.OrdinalIgnoreCase)
        || target.EndsWith(".asc", StringComparison.OrdinalIgnoreCase);

    /// <summary>An include that is a block of its own.</summary>
    private void Include(IncludeNode node)
    {
        if (!IsSource(node.Target) && Read(node.Target) is { } included)
        {
            // The header of the block maps the include line, so no line of the content has to.
            var runs = ImmutableArray.CreateBuilder<Run>(included.Length);
            AddIncluded(runs, included, -1);
            int dot = node.Target.LastIndexOf('.');
            string? language = dot > node.Target.LastIndexOf('/') + 1 ? CodeLanguages.FirstWord(node.Target[(dot + 1)..]) : null;
            AddCode(node, node.Start, node.End, runs.ToImmutable(), language, ImmutableArray<LinkInfo>.Empty);
            return;
        }

        // A paragraph that links to the included file.
        var builder = new RunBuilder(node.Start);
        _inlines.StartBlock();
        Write(builder, IncludeLabel(node), new CellStyle(StyleRole.Body), keepIndent: false);
        Add(node, BlockKind.Paragraph, node.Start, node.End, builder.Finish(), links: _inlines.Links);
    }

    /// <summary>
    /// The text of an include that is not shown, as a link: the label or the target of an AsciiDoc file, else the directive as
    /// written, since its file should have been shown.
    /// </summary>
    private InlineText IncludeLabel(IncludeNode node)
    {
        Line line = node.Line;
        Line label = line;
        bool source = IsSource(node.Target);
        if (source)
        {
            label = new Line(line.Start + 9, line.Start + 9 + node.TargetLength, line.Break);
            int open = label.End + 1;
            if (line.End - 1 > open)
            {
                AttributeList attributes = AttributeList.Parse(_text[open..(line.End - 1)]);
                AttributeValue? value = attributes.Named.TryGetValue("label", out AttributeValue named) && named.Length > 0 ? named
                    : attributes.Positional(0);
                if (value is { Length: > 0 } text)
                {
                    label = new Line(open + text.Start, open + text.Start + text.Length, line.Break);
                }
            }
        }

        var options = new InlineOptions { Attributes = node.Attributes, Subs = source ? Substitutions.Attributes : Substitutions.None };
        InlineText shown = _inlines.Parse([label], options);
        int link = _inlines.AddWrittenLink(node.Target, line.Start, line.End);
        for (int index = 0; index < shown.Count; index++)
        {
            shown[index].Link = link;
            shown[index].Flags |= InlineStyle.Link;
        }

        return shown;
    }
}
