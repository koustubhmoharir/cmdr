using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Tui;

internal sealed partial class RenderedView
{
    private readonly HashSet<int> _editableWhitespace = [];

    internal bool IsEditableWhitespaceOffset(int offset) => EditableFormatted && _editableWhitespace.Contains(offset);

    internal ViewEditResult ReplaceMarkdownSelection(SourceRange range, string typed) =>
        ViewEdit.ReplaceSelection(SelectionDocument(range.Start, range.End), range.Start, range.End, typed);

    // A word or selection may include edge spaces absent from the parser's runs.
    // Use the same cells the user selected, keeping unrelated blocks canonical
    // for the post-edit structure check.
    internal RenderDocument SelectionDocument(int start, int end)
    {
        if (!_editableWhitespace.Any(offset => start <= offset && offset < end)) return _document;
        var projected = EditableWhitespace.Project(_document, markdown: !IsAsciidoc);
        var blocks = _document.Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            var block = projected.Blocks[i];
            if (block.Start <= end && start <= block.End) blocks[i] = block;
        }
        return _document with { Blocks = blocks.ToImmutable() };
    }

    private RenderDocument WithEditableWhitespace(RenderDocument document) =>
        EditableWhitespace.Project(document, _editableWhitespace, markdown: !IsAsciidoc);
}
