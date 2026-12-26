using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Rendering;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tui;

/// <summary>Applies AsciiDoc's parsed styles to its source, once per buffer version.</summary>
internal sealed class AsciidocSourceTransformer(SourceEditor editor) : IVisualLineTransformer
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
            if (element is not TextRunElement || element.DocumentOffset < 0 || element.DocumentOffset >= _styles.Length) continue;
            SourceStyle style = _styles[element.DocumentOffset];
            if (!style.Applied) continue;
            element.Attribute = new Attribute(style.Delimiter ? MdColors.Dim : style.Foreground ?? normal.Foreground,
                style.Background ?? normal.Background, style.Flags | (style.Delimiter ? TextStyle.Faint : TextStyle.None));
        }
    }

    private static SourceStyle[] Build(string source)
    {
        var styles = new SourceStyle[source.Length];
        void Apply(int start, int end, Color? foreground = null, Color? background = null,
            TextStyle flags = TextStyle.None, bool delimiter = false)
        {
            for (int i = Math.Max(start, 0); i < Math.Min(end, styles.Length); i++)
            {
                SourceStyle old = styles[i];
                styles[i] = new SourceStyle(foreground ?? old.Foreground, background ?? old.Background,
                    old.Flags | flags, old.Delimiter || delimiter, true);
            }
        }

        RenderDocument document = AsciidocSyntax.Instance.Parse(source, TextMateColorizer.Shared);
        foreach (RenderBlock block in document.Blocks)
        {
            if (block.Kind == BlockKind.Heading)
            {
                Color heading = block.HeadingLevel switch { 1 => MdColors.HeadingOne, 2 => MdColors.HeadingTwo, 3 => MdColors.HeadingThree, _ => MdColors.HeadingOther };
                Apply(block.Start, block.End, heading, flags: TextStyle.Bold);
                int marker = block.Start;
                while (marker < block.End && marker < source.Length && source[marker] == '=') marker++;
                Apply(block.Start, marker, delimiter: true);
            }

            foreach (InlineSpan span in block.InlineSpans)
            {
                int outerStart = block.Start + span.OuterStart, outerEnd = block.Start + span.OuterEnd;
                int innerStart = block.Start + span.InnerStart, innerEnd = block.Start + span.InnerEnd;
                TextStyle flags = span.Kind switch
                {
                    InlineSpanKind.Strong => TextStyle.Bold,
                    InlineSpanKind.Emphasis => TextStyle.Italic,
                    InlineSpanKind.Strikethrough => TextStyle.Strikethrough,
                    InlineSpanKind.Link or InlineSpanKind.Image => TextStyle.Underline,
                    _ => TextStyle.None,
                };
                Color? foreground = span.Kind switch
                {
                    InlineSpanKind.Code => MdColors.CodeText,
                    InlineSpanKind.Link => MdColors.Link,
                    InlineSpanKind.Image => MdColors.Image,
                    _ => null,
                };
                Color? background = span.Kind == InlineSpanKind.Code ? MdColors.CodeBackground : null;
                if (AsciidocColors.Format.RoleOf(span.Opener) is { } role)
                {
                    (foreground, background) = AsciidocPalette.Combination(role);
                }
                Apply(outerStart, outerEnd, foreground, background, flags);
                Apply(outerStart, innerStart, delimiter: true);
                Apply(innerEnd, outerEnd, delimiter: true);
            }

            foreach (Run run in block.Runs)
            foreach (var cell in run.Cells)
            {
                if (!cell.IsMapped) continue;
                int start = block.Start + cell.Offset;
                if (block.Kind == BlockKind.Code && cell.Style.Token != CodeToken.None)
                    Apply(start, start + cell.Text.Length, MdColors.ForToken(cell.Style.Token));
                else if (cell.Style.Inline.HasFlag(InlineStyle.Link))
                    Apply(start, start + cell.Text.Length, MdColors.Link, flags: TextStyle.Underline);
            }
        }
        return styles;
    }

    private readonly record struct SourceStyle(Color? Foreground, Color? Background, TextStyle Flags, bool Delimiter, bool Applied);
}
