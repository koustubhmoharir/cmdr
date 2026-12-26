using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Mdedit.Core;
using Mdedit.Core.Render;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Rendering;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tui;

/// <summary>Applies parsed Markdown styles to source characters, combining nested inline styles.</summary>
internal sealed class MarkdownSourceTransformer(SourceEditor editor) : IVisualLineTransformer
{
    private int _version = -1;
    private SourceStyle[] _styles = [];

    public void Transform(CellVisualLine line)
    {
        if (editor.Buffer.TextLength > 1_000_000) return;
        if (_version != editor.Version)
        {
            _styles = Build(editor.Buffer.Text);
            _version = editor.Version;
        }

        Attribute normal = editor.GetAttributeForRole(VisualRole.Normal);
        foreach (CellVisualLineElement element in line.Elements)
        {
            if (element is not TextRunElement || element.DocumentOffset >= _styles.Length) continue;
            SourceStyle style = _styles[element.DocumentOffset];
            if (style.Skip) continue;
            Color foreground = style.Delimiter ? MdColors.Dim : style.Color ?? normal.Foreground;
            Color background = style.InlineCode ? MdColors.CodeBackground : normal.Background;
            element.Attribute = new Attribute(foreground, background, style.Flags | (style.Delimiter ? TextStyle.Faint : TextStyle.None));
        }
    }

    private static SourceStyle[] Build(string source)
    {
        var styles = new SourceStyle[source.Length];
        Array.Fill(styles, new SourceStyle(null, TextStyle.None, false, true));
        void Apply(int start, int end, Color? color = null, TextStyle flags = TextStyle.None, bool delimiter = false, bool inlineCode = false)
        {
            for (int i = Math.Max(0, start); i <= end && i < styles.Length; i++)
            {
                SourceStyle previous = styles[i];
                styles[i] = new SourceStyle(color ?? previous.Color, previous.Flags | flags,
                    previous.Delimiter || delimiter, false, previous.InlineCode || inlineCode);
            }
        }

        void Inline(Inline inline)
        {
            int start = inline.Span.Start, end = inline.Span.End;
            if (inline is EmphasisInline emphasis)
            {
                TextStyle flag = emphasis.DelimiterChar == '~' ? TextStyle.Strikethrough : emphasis.DelimiterCount >= 2 ? TextStyle.Bold : TextStyle.Italic;
                Apply(start, end, flags: flag);
                Apply(start, start + emphasis.DelimiterCount - 1, delimiter: true);
                Apply(end - emphasis.DelimiterCount + 1, end, delimiter: true);
            }
            else if (inline is CodeInline)
            {
                Apply(start, end, MdColors.CodeText, inlineCode: true);
                int count = 0;
                while (start + count <= end && source[start + count] == '`') count++;
                Apply(start, start + count - 1, delimiter: true);
                Apply(end - count + 1, end, delimiter: true);
            }
            else if (inline is LinkInline link)
            {
                Apply(start, end, link.IsImage ? MdColors.Image : MdColors.Link, TextStyle.Underline);
                int labelStart = start + (link.IsImage ? 2 : 1);
                int labelEnd = link.LastChild?.Span.End ?? labelStart - 1;
                Apply(start, labelStart - 1, delimiter: true);
                Apply(labelEnd + 1, end, delimiter: true);
            }
            if (inline is ContainerInline container)
                for (Inline? child = container.FirstChild; child != null; child = child.NextSibling) Inline(child);
        }

        void Block(Block block)
        {
            if (block is FencedCodeBlock fenced)
            {
                // Keep the lexical fallback on fence lines and when no grammar is available.
                int start = Math.Max(0, block.Span.Start);
                int end = Math.Min(source.Length - 1, block.Span.End);
                for (int i = start; i <= end; i++) styles[i] = styles[i] with { Skip = true };
                int first = source.IndexOf('\n', start);
                int last = end >= 0 ? source.LastIndexOf('\n', end) : -1;
                string? language = CodeLanguages.Normalize(fenced.Info);
                if (first >= 0 && last > first && language != null)
                {
                    int codeStart = first + 1;
                    string code = source[codeStart..last];
                    var spans = TextMateColorizer.Shared.Colorize(code, language);
                    if (spans != null)
                    {
                        foreach (CodeSpan span in spans)
                        {
                            Color? color = MdColors.ForToken(span.Token);
                            for (int i = codeStart + span.Start; i < codeStart + span.Start + span.Length && i < last; i++)
                                styles[i] = new SourceStyle(color, TextStyle.None, false, false);
                        }
                    }
                }
                return;
            }
            if (block is HeadingBlock heading)
            {
                Color color = heading.Level switch { 1 => MdColors.HeadingOne, 2 => MdColors.HeadingTwo, 3 => MdColors.HeadingThree, _ => MdColors.HeadingOther };
                Apply(block.Span.Start, block.Span.End, color, TextStyle.Bold);
                int at = block.Span.Start;
                while (at <= block.Span.End && at < source.Length && source[at] == '#') at++;
                Apply(block.Span.Start, at - 1, delimiter: true);
            }
            if (block is LeafBlock leaf && leaf.Inline is { } inlines) Inline(inlines);
            if (block is ContainerBlock container)
                foreach (Block child in container) Block(child);
        }
        Block(MdPipeline.Parse(source));
        return styles;
    }

    private readonly record struct SourceStyle(Color? Color, TextStyle Flags, bool Delimiter, bool Skip, bool InlineCode = false);
}
