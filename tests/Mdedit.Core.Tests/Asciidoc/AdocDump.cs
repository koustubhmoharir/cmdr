using System.Text;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>
/// Compact renderings of a parsed AsciiDoc document. A block is its kind (with the level of a heading and the language of a
/// code block), its containers and its runs separated by <c>/</c>. Text in a style or a role is <c>{style:text}</c>, and a link
/// is <c>{link0:text}</c>.
/// </summary>
internal static class AdocDump
{
    public static RenderDocument Parse(string text, IIncludeSource? includes = null) => AsciidocSyntax.Instance.Parse(text, null, includes);

    /// <summary>The blocks of a source, one line each.</summary>
    public static string Of(string text, IIncludeSource? includes = null) => Of(Parse(text, includes));

    public static string Of(RenderDocument doc) => string.Join('\n', doc.Blocks.Select(Block));

    private static string Block(RenderBlock block)
    {
        var line = new StringBuilder(block.Kind switch
        {
            BlockKind.Heading => $"H{block.HeadingLevel}",
            BlockKind.Code => $"Code({block.Language ?? "-"})",
            BlockKind.ThematicBreak => "Break",
            _ => block.Kind.ToString(),
        });
        foreach (Container container in block.Containers)
        {
            string name = container.Kind switch
            {
                ContainerKind.Quote => "quote",
                ContainerKind.Alert => container.Alert.ToString().ToLowerInvariant(),
                ContainerKind.BulletItem => "bullet" + container.BulletDepth,
                ContainerKind.OrderedItem => (container.IsGenerated ? "number " : "written ") + container.Marker,
                _ => "indent",
            };
            line.Append(" [").Append(name).Append(container.IsFirstLeaf ? "*" : string.Empty).Append(']');
        }

        if (block.Table is { } table)
        {
            line.Append(' ').AppendJoin(" // ", table.Rows.Select(row =>
                (row.IsHeader ? "head: " : string.Empty) + string.Join(" | ", row.Cells.Select(Run))));
        }
        else if (block.Runs.Length > 0)
        {
            line.Append(": ").AppendJoin(" / ", block.Runs.Select(Run));
        }

        return line.ToString();
    }

    private static string Run(Run run)
    {
        var text = new StringBuilder();
        for (int index = 0; index < run.Cells.Length;)
        {
            string style = Style(run.Cells[index]);
            var part = new StringBuilder();
            while (index < run.Cells.Length && Style(run.Cells[index]) == style)
            {
                part.Append(run.Cells[index++].Text);
            }

            text.Append(style.Length == 0 ? part.ToString() : $"{{{style}:{part}}}");
        }

        return text.ToString();
    }

    private static string Style(Cell cell)
    {
        var names = new List<string>();
        if (cell.Style.Role is not (StyleRole.Body or StyleRole.Heading or StyleRole.CodeBlock))
        {
            names.Add(cell.Style.Role.ToString());
        }

        InlineStyle flags = cell.Style.Inline;
        if (flags.HasFlag(InlineStyle.Emphasis)) names.Add("em");
        if (flags.HasFlag(InlineStyle.Strong)) names.Add("strong");
        if (flags.HasFlag(InlineStyle.Code)) names.Add("code");
        if (flags.HasFlag(InlineStyle.Image)) names.Add("img");
        if (cell.LinkId >= 0) names.Add("link" + cell.LinkId);
        return string.Join('+', names);
    }
}
