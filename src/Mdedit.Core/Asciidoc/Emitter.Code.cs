using System.Collections.Immutable;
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

    private readonly IIncludeSource? _includes;
    private readonly Dictionary<string, string[]?> _read = new(StringComparer.Ordinal);
    private int _included;

    private void Code(CodeNode node)
    {
        string? language = CodeLanguages.FirstWord(node.Language);
        var style = new CellStyle(StyleRole.CodeBlock);
        var runs = ImmutableArray.CreateBuilder<Run>(node.Lines.Count);
        var links = new List<LinkInfo>();
        foreach (Line line in node.Lines)
        {
            ReadOnlySpan<char> content = _text.AsSpan(line.Start, line.Length);
            if (!LineRules.TryInclude(content, out int targetLength))
            {
                runs.Add(RunBuilder.Line(_text, line.Start, line.End, style, node.Start));
                continue;
            }

            string target = node.Attributes.Substitute(_text.Substring(line.Start + 9, targetLength));
            // Content with no character has nowhere for the caret to rest, so the directive stays.
            if (!IsSource(target) && Read(target) is { } included && included.Any(text => text.Length > 0))
            {
                AddIncluded(runs, included, line.Start - node.Start);
            }
            else
            {
                Run written = RunBuilder.Line(_text, line.Start, line.End, style, node.Start);
                runs.Add(written with { Cells = written.Cells.Select(cell => cell with { LinkId = links.Count }).ToImmutableArray() });
                links.Add(new LinkInfo(links.Count, target, line.Start, line.End, false));
            }
        }

        AddCode(node, node.Start, node.End, runs.ToImmutable(), language, links.ToImmutableArray());
    }

    private void AddCode(Node node, int start, int end, ImmutableArray<Run> runs, string? language, ImmutableArray<LinkInfo> links)
    {
        string? languageId = CodeLanguages.Normalize(language);
        Add(node, BlockKind.Code, start, end, CodeColoring.Apply(_colorizer, runs, languageId), language: language, languageId: languageId, links: links);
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

    /// <summary>The lines of an included file, or null when it is not shown.</summary>
    private string[]? Read(string target)
    {
        if (!_read.TryGetValue(target, out string[]? lines))
        {
            string? content = _includes?.Read(target);
            if (content is not null)
            {
                content = content.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                content = content.EndsWith('\n') ? content[..^1] : content;
                lines = content.Length <= MaxIncluded ? content.Split('\n') : null;
            }

            _read[target] = lines;
        }

        if (lines is null)
        {
            return null;
        }

        int length = lines.Sum(line => line.Length + 1);
        if (length > MaxIncluded - _included)
        {
            return null;
        }

        _included += length;
        return lines;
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

        IncludeLink(node);
    }

    /// <summary>A paragraph that links to the included file, or the directive as written when the file should have been shown.</summary>
    private void IncludeLink(IncludeNode node)
    {
        Line line = node.Line;
        Line label = line;
        if (IsSource(node.Target))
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

        var builder = new RunBuilder(node.Start);
        var options = new InlineOptions { Attributes = node.Attributes, Verbatim = true };
        _inlines.StartBlock();
        InlineText shown = _inlines.Parse([label], options);
        for (int index = 0; index < shown.Count; index++)
        {
            shown[index].Link = 0;
            shown[index].Flags |= InlineStyle.Link;
        }

        Write(builder, shown, new CellStyle(StyleRole.Body), keepIndent: false);
        ImmutableArray<LinkInfo> links = ImmutableArray.Create(new LinkInfo(0, node.Target, line.Start, line.End, false));
        Add(node, BlockKind.Paragraph, node.Start, node.End, builder.Finish(), links: links);
    }
}
