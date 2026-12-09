namespace Mdedit.Tui;

/// <summary>
/// The mode a run starts in, from the command line: read mode (no flag), the editable view (<c>-e</c>, <c>--edit</c>) or the source editor
/// (<c>-s</c>, <c>--source</c>). A new file and a large file open in edit mode whatever the choice.
/// </summary>
internal enum StartMode
{
    /// <summary>Read mode: the rendered view, read-only.</summary>
    Read,

    /// <summary>The editable view.</summary>
    View,

    /// <summary>The source editor (edit mode).</summary>
    Source,
}
