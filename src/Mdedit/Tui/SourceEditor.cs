using System.Reflection;
using Shared.Tui;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Document.Folding;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// The source editor of edit mode, and the one copy of the document's text: its <see cref="Editor.Document"/> is the source buffer that
/// both modes show. It is a <see cref="TextArea"/> with Markdown highlighting, word wrap on, the fold gutter, and the line numbers when
/// <see cref="ShowLineNumbers"/> is set. Alt+W toggles the wrap
/// (<see cref="Wrap"/>), Alt+Z folds or unfolds the unit under the caret (<see cref="ToggleFoldAtCaret"/>), and Ctrl+Up and Ctrl+Down scroll one
/// row keeping the caret (<see cref="ScrollRow"/>). Its undo history is the buffer's, so <see cref="Undo"/>
/// undoes and redoes in either mode.
/// </summary>
/// <remarks>
/// <para>
/// <b>Wrap.</b> The editor wraps only while it is shown. While it is hidden (view mode) and once it is disposed it does not wrap, because
/// Terminal.Gui.Editor's word wrap takes time quadratic in a line's length and the hidden editor has no use for it. <see cref="Wrap"/> is
/// the user's choice and is kept across hiding and showing.
/// </para>
/// <para>
/// <b>Version.</b> <see cref="Version"/> counts the document's changes, undo and redo included. The window compares it with the version
/// its rendered view was built from, so a render happens only when the text moved.
/// </para>
/// <para>
/// <b>Folds.</b> The fold gutter (<see cref="GutterOptions.Folding"/>, two columns, as the view's) shows the folds and toggles them on a
/// click; the folds themselves are <see cref="EditorFolds"/>'s. Alt+Z toggles the unit under the caret, the same unit the view's Alt+Z
/// toggles: the folding headed on the caret's line, else the innermost folding around the caret. It is handled here rather than bound to
/// the editor's own toggle, which folds the outermost folding around the caret (a document's title would fold the whole document). The
/// editor then moves the caret to the head line of a fold it has folded over.
/// </para>
/// <para>
/// <b>Highlighting.</b> The built-in definition is <see cref="HighlightingName"/> (the <c>MarkDown-Mode</c> grammar), found through the
/// default <see cref="HighlightingManager"/>. A missing definition is a broken installation and fails the editor's construction.
/// </para>
/// </remarks>
internal sealed class SourceEditor : TextArea
{
    /// <summary>The name of the built-in Markdown highlighting definition, as <see cref="HighlightingManager"/> registers it.</summary>
    internal const string HighlightingName = "MarkDown";

    /// <summary>The extension whose definition is used when the name is not found.</summary>
    internal const string HighlightingExtension = ".md";

    /// <summary>The key that toggles word wrap.</summary>
    internal static readonly Key WrapKey = Key.W.WithAlt;

    /// <summary>
    /// The key that folds or unfolds the unit under the caret: the folding headed on the caret's line, else the innermost folding that
    /// contains the caret (the same unit as the view's <c>RenderedView.ToggleFoldKey</c>).
    /// </summary>
    internal static readonly Key FoldKey = Key.Z.WithAlt;

    /// <summary>The key that scrolls the content up by one row, which moves the top line to the row above and keeps the caret.</summary>
    internal static readonly Key ScrollUpKey = Key.CursorUp.WithCtrl;

    /// <summary>The key that scrolls the content down by one row, which moves the top line to the row below and keeps the caret.</summary>
    internal static readonly Key ScrollDownKey = Key.CursorDown.WithCtrl;

    /// <summary>The name of the editor's private method that gives the caret's visible line index, the coordinate of <c>Viewport.Y</c>.</summary>
    private const string CaretVisibleLineMethodName = "GetCaretVisibleLineIndex";

    private int _version;

    /// <summary>The user's word wrap choice, which <see cref="ApplyWrap"/> applies to the editor's <see cref="WordWrap"/> while it is shown.</summary>
    private bool _wrap = true;

    /// <summary>
    /// Creates an empty editor with Tab inserting tabs, word wrap on (while it is shown), the fold gutter, Alt+Z handled as the fold toggle,
    /// and the Markdown highlighting.
    /// </summary>
    /// <exception cref="InvalidOperationException">The built-in Markdown highlighting definition cannot be found.</exception>
    public SourceEditor()
    {
        TabInserts = true;
        ApplyWrap();
        GutterOptions = GutterOptions.Folding;
        HighlightingDefinition = HighlightingManager.Instance.GetDefinition(HighlightingName)
            ?? HighlightingManager.Instance.GetDefinitionByExtension(HighlightingExtension)
            ?? throw new InvalidOperationException($"The highlighting definition '{HighlightingName}' is not available.");
        Buffer.TextChanged += (_, _) =>
        {
            _version++;
            BufferChanged?.Invoke();
        };
    }

    /// <summary>
    /// Whether the editor's gutter shows the line numbers, beside the fold gutter (<see cref="GutterOptions.LineNumbers"/> with
    /// <see cref="GutterOptions.Folding"/>). The editor's own gutter, so the line numbers follow the edits. Off by default; the window sets it
    /// from the run's <see cref="DisplayOptions"/>.
    /// </summary>
    public bool ShowLineNumbers
    {
        get => GutterOptions.HasFlag(GutterOptions.LineNumbers);
        set => GutterOptions = value ? GutterOptions.LineNumbers | GutterOptions.Folding : GutterOptions.Folding;
    }

    /// <summary>The source buffer: the editor's document, which holds the text of both modes. It is never null once the editor is constructed.</summary>
    public TextDocument Buffer => Document ?? throw new InvalidOperationException("The editor has no document.");

    /// <summary>Raised after each change of the document, undo and redo included, so that the window can update the title.</summary>
    public event Action? BufferChanged;

    /// <summary>Raised when a key reaches the editor, before it is handled, so that the window can clear a transient message.</summary>
    public event Action? KeyPressed;

    /// <summary>The number of changes the document has had. It only increases.</summary>
    public int Version => _version;

    /// <summary>
    /// The user's word wrap choice. The editor's <see cref="WordWrap"/> is this choice while the editor is shown, and off otherwise (see
    /// the remarks of the class).
    /// </summary>
    public bool Wrap
    {
        get => _wrap;
        set
        {
            _wrap = value;
            ApplyWrap();
        }
    }

    /// <summary>
    /// The offset that the selection starts from, the end that is not the caret; null when nothing is selected. It is the anchor of a
    /// selection that the view shows as the same range.
    /// </summary>
    public int? SelectionAnchor => HasSelection ? CaretOffset == SelectionEnd ? SelectionStart : SelectionEnd : null;

    /// <summary>
    /// Places the caret at an offset, with the selection from an anchor to it when the anchor is another offset (else no selection).
    /// Offsets are clamped to the text. The editor's caret setter clears a selection and its selection API sets the caret at the end of a
    /// range, so a selection that runs backward (the caret before the anchor) is placed with the caret at its end. <see cref="SelectMatch"/>
    /// places the caret at the start of a range instead.
    /// </summary>
    /// <param name="offset">The caret's offset.</param>
    /// <param name="anchor">The offset the selection starts from, or null for none.</param>
    public void PlaceCaret(int offset, int? anchor)
    {
        int length = Buffer.TextLength;
        int caret = Math.Clamp(offset, 0, length);
        if (anchor is { } from && Math.Clamp(from, 0, length) is int start && start != caret)
        {
            // SelectRange leaves the caret at the range's end, which is right for a forward selection; a backward one (the anchor after
            // the caret) is extended backward from the anchor so that the caret ends where it was.
            if (start < caret)
            {
                SelectRange(start, caret - start);
            }
            else
            {
                SelectMatch(caret, start);
            }

            return;
        }

        ClearSelection();
        CaretOffset = caret;
    }

    /// <summary>
    /// Selects a source range with the caret at its start, which is how a search match is shown. <c>SelectRange</c> puts the caret at the end,
    /// and the editor has no public way to start a selection from its end, so the caret goes to the end and the selection is extended backward
    /// with the editor's own Shift+Left, one grapheme at a time, until the caret is at the start. Offsets are clamped to the text.
    /// </summary>
    /// <param name="start">The first offset of the range.</param>
    /// <param name="end">The offset after the range's last character; an end before the start selects nothing.</param>
    public void SelectMatch(int start, int end)
    {
        int length = Buffer.TextLength;
        int from = Math.Clamp(start, 0, length);
        int to = Math.Clamp(end, from, length);
        ClearSelection();
        CaretOffset = to;
        while (CaretOffset > from)
        {
            int before = CaretOffset;
            NewKeyDownEvent(Key.CursorLeft.WithShift);
            if (CaretOffset >= before)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Scrolls the content by one row for Ctrl+Up and Ctrl+Down (see <see cref="ScrollRow"/>), toggles <see cref="Wrap"/> for Alt+W, toggles
    /// the fold under the caret for Alt+Z (see <see cref="ToggleFoldAtCaret"/>), and leaves every other key to the text area. Returns true
    /// when the key was handled.
    /// </summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        KeyPressed?.Invoke();
        if (key == WrapKey)
        {
            Wrap = !Wrap;
            return true;
        }

        if (key == FoldKey)
        {
            ToggleFoldAtCaret();
            return true;
        }

        if (key == ScrollUpKey || key == ScrollDownKey)
        {
            ScrollRow(key == ScrollDownKey ? 1 : -1);
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>
    /// Folds or unfolds the unit under the caret, as the view's Alt+Z does: the folding that starts on the caret's line (the editor's own
    /// choice when several start there), else the innermost folding that contains the caret, which is the one that starts last (the
    /// smallest one on a tie). Nothing happens without folds. The editor moves the caret to the head line of a fold it folds over.
    /// </summary>
    private void ToggleFoldAtCaret()
    {
        FoldingManager? folds = FoldingManager;
        if (folds == null)
        {
            return;
        }

        int caret = CaretOffset;
        int line = Buffer.GetLineByOffset(caret).LineNumber;
        FoldingSection? target = folds.GetFoldingAtLine(line)
            ?? folds.GetFoldingsContaining(caret).OrderByDescending(folding => folding.StartOffset).ThenBy(folding => folding.EndOffset).FirstOrDefault();
        if (target != null)
        {
            target.IsFolded = !target.IsFolded;
        }
    }

    /// <summary>
    /// Scrolls the viewport by one visible row, and leaves the caret and the selection where they are. Nothing changes when the viewport is
    /// already at an end of the content, or when the caret's row would leave the viewport after the scroll. The caret's row is the visible
    /// line index less the viewport's top, so the index is the one the editor scrolls by (wrapped rows and folds included).
    /// </summary>
    /// <param name="delta">The rows to scroll: 1 moves the top row down (the content up), -1 moves it up.</param>
    private void ScrollRow(int delta)
    {
        int target = Viewport.Y + delta;
        int maxTop = Math.Max(0, GetContentHeight() - Viewport.Height);
        if (target < 0 || target > maxTop)
        {
            return;
        }

        // The rows move with the top, so the caret's row after the scroll is its row before it, less the delta.
        int row = CaretVisibleLineIndex(this) - target;
        if (row < 0 || row >= Viewport.Height)
        {
            return;
        }

        // The base's ScrollVertical does not clamp, so the ends are checked above.
        ScrollVertical(delta);
        SetNeedsDraw();
    }

    /// <summary>
    /// Reads the index of the caret's visible line, which is the coordinate of the viewport's <c>Y</c>, from the editor's private
    /// <c>GetCaretVisibleLineIndex</c>. Terminal.Gui.Editor does not give the caret's visual row in its public API. The method's name is
    /// <see cref="CaretVisibleLineMethodName"/>; the scrolling tests fail if the package renames it. A missing method is a broken build, so
    /// it throws rather than scrolling by the wrong row.
    /// </summary>
    /// <param name="editor">The editor whose caret is read.</param>
    /// <returns>The index of the caret's visible line.</returns>
    /// <exception cref="InvalidOperationException">The method cannot be found, or does not return an integer.</exception>
    private static int CaretVisibleLineIndex(Editor editor)
    {
        MethodInfo method = typeof(Editor).GetMethod(CaretVisibleLineMethodName, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"Terminal.Gui.Editor no longer has the method '{CaretVisibleLineMethodName}', so the source editor cannot scroll by a row.");
        return method.Invoke(editor, null) is int line
            ? line
            : throw new InvalidOperationException($"The method '{CaretVisibleLineMethodName}' of the editor does not return an integer.");
    }

    /// <summary>Applies the wrap choice as the editor's word wrap: on only while the editor is shown.</summary>
    private void ApplyWrap() => WordWrap = _wrap && Visible;

    /// <summary>Applies the wrap choice when the editor is shown or hidden, so that a hidden editor does not wrap.</summary>
    /// <inheritdoc/>
    protected override void OnVisibleChanged()
    {
        base.OnVisibleChanged();
        ApplyWrap();
    }

    /// <summary>
    /// Turns word wrap off before the base disposal. The editor's dispose recomputes its wrap map (it sets FoldingManager to null), which
    /// in Terminal.Gui.Editor's word wrap is quadratic in a line's length, so the wrap is turned off first.
    /// </summary>
    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            WordWrap = false;
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Undoes or redoes one step of the document's history and reports where the change was. The position is the offset just after the
    /// first changed text (the end of what was restored, or the place of what was removed).
    /// </summary>
    /// <param name="redo">True to redo, false to undo.</param>
    /// <returns>The caret offset for the change, or null when there was nothing to undo or redo.</returns>
    public int? Undo(bool redo)
    {
        TextDocument buffer = Buffer;
        int? caret = null;
        void Capture(object? sender, TextChangeEventArgs args) => caret ??= args.Offset + args.InsertionLength;

        ((IDocument)buffer).TextChanged += Capture;
        try
        {
            if (redo)
            {
                if (buffer.UndoStack.CanRedo)
                {
                    buffer.UndoStack.Redo();
                }
            }
            else if (buffer.UndoStack.CanUndo)
            {
                buffer.UndoStack.Undo();
            }
        }
        finally
        {
            ((IDocument)buffer).TextChanged -= Capture;
        }

        return caret;
    }
}
