using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Tui;

internal sealed partial class RenderedView
{
    private readonly HashSet<int> _editableWhitespace = [];

    internal bool IsEditableWhitespaceOffset(int offset) => EditableFormatted && _editableWhitespace.Contains(offset);

    private RenderDocument WithEditableWhitespace(RenderDocument document) =>
        EditableWhitespace.Project(document, _editableWhitespace);
}
