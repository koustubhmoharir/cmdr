using System.Drawing;
using System.Runtime.CompilerServices;
using Dbx.Core.Language;
using Dbx.Core.Schema;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The editor of a query tab: a <see cref="TextArea"/> with the keyword and template completion of <see cref="SqlCompletion"/>. The popup
/// (<see cref="CompletionPopup"/>) is a view of the host window, drawn over the editor; its state is a <see cref="CompletionSession"/>.
/// </summary>
/// <remarks>
/// <para>
/// The keys of an open popup are taken in <see cref="OnKeyDown"/>, which runs before the editor and the window see them: Up, Down, Page Up and
/// Page Down move the selection; Tab and Enter insert it; Space inserts it and types a space when the popup is committing, and only types the
/// space when it is suggesting; Esc closes it. Ctrl+Space always opens the completion in committing mode and is consumed here, so the window
/// never sees it from the editor. Every other key goes to the editor.
/// </para>
/// <para>
/// The editor does not insert a typed character or run a command inside <see cref="OnKeyDown"/>: the framework does that after the override
/// returns (a bound command, or the typed text in <c>OnKeyDownNotHandled</c>). So the popup is recomputed where the change happens, in the
/// content-change and caret-change events. A content change that a typed printable key made, inserting exactly one character in place of
/// nothing or of the selection it replaced, may open a closed popup in suggesting mode when the result opens by itself; any other change
/// (a paste, an undo, a Backspace, a programmatic change) only refilters an open popup. An open popup closes when a selection is made or
/// nothing is offered, when the editor loses the focus, and when it becomes invisible.
/// </para>
/// <para>
/// The schema of the connection comes through a callback, so the completion can use it when it is loaded. A typed character that does not open
/// the popup leaves a pending opening, valid while the text and the caret stay as they were: when the columns the statement needs arrive
/// (<see cref="SchemaChanged"/>), the popup opens by itself if the completion now opens by itself. The editor asks the window for the columns
/// that the statement's references need after each change (see <see cref="AskForColumns"/>).
/// </para>
/// <para>
/// The popup's place is the row below the caret, or above it when the host has no room below; its left edge is the start of the replaced range,
/// moved left to stay inside the host. The caret is <see cref="View.Cursor"/>'s position, which the editor sets when it draws and which is not
/// current straight after a key. So the popup is placed when the change is made and again after each draw of the editor (<see cref="View.DrawComplete"/>),
/// and the second placement is the one that counts on screen.
/// </para>
/// <para>
/// Ctrl+K comments or uncomments the lines of the selection, or the caret's line without a selection, with <c>--</c> (see <see cref="ToggleComment"/>).
/// It is taken in <see cref="OnKeyDown"/> before the editor sees it; the editor binds nothing to Ctrl+K itself.
/// </para>
/// </remarks>
internal sealed class QueryEditor : TextArea
{
    /// <summary>The key that opens the completion, in committing mode.</summary>
    private static readonly Key CompleteKey = Key.Space.WithCtrl;

    /// <summary>The key that comments or uncomments the lines, as <see cref="ToggleComment"/> does.</summary>
    private static readonly Key CommentKey = Key.K.WithCtrl;

    /// <summary>The SQL line comment that <see cref="ToggleComment"/> writes and removes.</summary>
    private const string CommentPrefix = "--";

    private readonly SqlVocabulary? _vocabulary;
    private readonly Func<IReadOnlyCollection<string>> _variables;
    private readonly Func<ISchemaInfo?> _schema;
    private readonly Action<IReadOnlyList<SchemaObject>> _requestColumns;
    private readonly View _host;
    private readonly CompletionSession _session = new();
    private readonly CompletionPopup _popup;
    private int? _contextOffset;

    // The number of content changes so far: a pending opening is valid only for the text it was made for.
    private int _contentVersion;

    // The content version and the caret offset of a typed character whose completion did not open the popup, when it was made: the popup may still
    // open by itself when the schema arrives, while the text and the caret are the same. Null when there is none.
    private (int Version, int Caret)? _pendingOpening;

    // What the key being handled was, for the change it may make: a printable key, with the length of the selection it replaces and the text's
    // length. The change comes after OnKeyDown returns, so these are read by the content-change event, and cleared when it has been read.
    private bool _keyTyped;
    private int _selectionLengthBeforeKey;
    private int _lengthBeforeKey;

    // Set while an accept replaces the range, so that the change it makes does not reopen the popup.
    private bool _accepting;

    /// <summary>
    /// Creates an editor for a query tab. The popup is added to the host at once, above the host's other views, and it is removed and disposed
    /// with the editor.
    /// </summary>
    /// <param name="vocabulary">The vocabulary of the connection's SQL dialect, or null when completion is off.</param>
    /// <param name="variables">Returns the names of the connection's variables, for the placeholder <c>{{.</c>.</param>
    /// <param name="host">The view that the popup is added to: the window whose coordinates the popup uses.</param>
    /// <param name="schema">Returns the schema of the connection for the completion, or null while it is not loaded.</param>
    /// <param name="requestColumns">Asks for the columns of the tables and views the statement uses; the window loads those that are not loaded.</param>
    /// <param name="showDefinition">Shows the definition at the offset chosen in the context menu.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public QueryEditor(
        SqlVocabulary? vocabulary,
        Func<IReadOnlyCollection<string>> variables,
        View host,
        Func<ISchemaInfo?> schema,
        Action<IReadOnlyList<SchemaObject>> requestColumns,
        Action<int> showDefinition)
    {
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(requestColumns);
        ArgumentNullException.ThrowIfNull(showDefinition);
        _vocabulary = vocabulary;
        _variables = variables;
        _schema = schema;
        _requestColumns = requestColumns;
        _host = host;
        ContextMenu!.Root!.Add(new Line(), new MenuItem("Show definition", Key.F12, () => showDefinition(_contextOffset ?? CaretOffset)));
        _popup = new CompletionPopup(_session);
        _popup.ItemClicked += AcceptClicked;
        host.Add(_popup);

        ContentChanged += (_, _) => OnContentChanged();
        CaretChanged += (_, _) => Sync(typedCharacter: false);

        // The caret's position is set when the editor draws, so the popup is placed again after each draw of the editor, when the position is current.
        DrawComplete += (_, _) =>
        {
            if (_session.IsOpen && Visible)
            {
                PlacePopup();
            }
        };
        VisibleChanged += (_, _) =>
        {
            if (!Visible)
            {
                CloseCompletion();
            }
        };
    }

    /// <summary>The state of the completion popup. Tests read it.</summary>
    internal CompletionSession Completion => _session;

    /// <summary>The popup view. Tests read its drawn rows and its place.</summary>
    internal CompletionPopup Popup => _popup;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        _contextOffset = null;

        // Every key starts a new change, so the flags describe this key, even when it changes nothing.
        _keyTyped = IsTypedCharacter(key);
        _selectionLengthBeforeKey = SelectionLength;
        _lengthBeforeKey = Document?.TextLength ?? 0;

        if (key == CompleteKey)
        {
            OpenCompletion();
            return true;
        }

        if (key == CommentKey)
        {
            ToggleComment();
            return true;
        }

        if (_session.IsOpen && HandleOpenPopupKey(key))
        {
            return true;
        }

        return base.OnKeyDown(key);
    }

    // The pinned editor does not expose hit testing publicly. Use its own mapping so tabs, scrolling and wide characters match its rendering.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "MousePositionToOffset")]
    private static extern int MouseOffset(Terminal.Gui.Editor.Editor editor, Point position);

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            _contextOffset = MouseOffset(this, ScreenToViewport(mouse.ScreenPosition));
        }

        return base.OnMouseEvent(mouse);
    }

    /// <inheritdoc/>
    protected override void OnHasFocusChanged(bool newHasFocus, View? previousFocusedView, View? focusedView)
    {
        base.OnHasFocusChanged(newHasFocus, previousFocusedView, focusedView);
        if (!newHasFocus)
        {
            CloseCompletion();
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_popup.SuperView == _host)
            {
                _host.Remove(_popup);
            }

            _popup.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Opens the completion in committing mode at the caret, as Ctrl+Space does; an open popup is refiltered and made committing. When nothing is
    /// offered, or there is no vocabulary, the popup closes. The window calls this for the Complete command.
    /// </summary>
    internal void OpenCompletion()
    {
        CompletionResult? result = CompletionAtCaret();
        if (result is null)
        {
            CloseCompletion();
            return;
        }

        if (_session.IsOpen)
        {
            _session.Refilter(result);
            _session.Commit();
        }
        else
        {
            _pendingOpening = null;
            _session.Open(result, CompletionMode.Committing);
        }

        UpdatePopup();
    }

    /// <summary>Closes the popup without inserting anything. The window calls this when a query starts, so that no popup stays over the run.</summary>
    internal void CloseCompletion()
    {
        _session.Close();
        UpdatePopup();
    }

    /// <summary>
    /// Comments the lines of the selection with <c>--</c>, or uncomments them when every non-blank one is commented (see <see cref="LineComments"/>).
    /// The lines are those the selection touches, except that a selection that ends at column 0 of a line after its first line leaves that line out;
    /// without a selection they are the caret's line. Nothing is done when the editor is read-only or has no document.
    /// </summary>
    /// <remarks>
    /// The edits are one undo step, and they close an open completion popup without opening one: the change is not a typed character. The caret
    /// and the selection stay on the characters they were on. A position after an edit moves with the text, and a position inside removed text
    /// (the prefix and its space) goes to where the removal was. A caret at an insertion moves past the inserted prefix, so it stays on its
    /// character. The selection's start at an insertion stays before the prefix, and its end moves past it, so the selection covers each of its
    /// lines with the prefix. The selection is made forward, with the caret at its end, even when it was made backward: the editor has no call that
    /// sets the caret at the start of a selection without clearing it.
    /// </remarks>
    internal void ToggleComment()
    {
        TextDocument? document = Document;
        if (ReadOnly || document is null)
        {
            return;
        }

        CloseCompletion();
        _keyTyped = false;
        ClearAdditionalCarets();

        bool hadSelection = HasSelection;
        int caret = CaretOffset;
        int selectionStart = SelectionStart;
        int selectionEnd = SelectionEnd;

        DocumentLine first = document.GetLineByOffset(hadSelection ? selectionStart : caret);
        DocumentLine last = document.GetLineByOffset(hadSelection ? selectionEnd : caret);
        if (hadSelection && last != first && selectionEnd == last.Offset)
        {
            last = last.PreviousLine ?? first;
        }

        var lines = new List<DocumentLine>();
        var texts = new List<string>();
        DocumentLine line = first;
        while (true)
        {
            lines.Add(line);
            texts.Add(document.GetText(line.Offset, line.Length));
            if (line == last)
            {
                break;
            }

            line = line.NextLine!;
        }

        // The edits are positioned in the document before any change is made, and applied from the last one to the first, so that each
        // position is still valid when its edit is made.
        IReadOnlyList<LineEdit> edits = LineComments.Toggle(texts, 0, texts.Count - 1, CommentPrefix);
        var changes = edits
            .Select(edit => (Offset: lines[edit.Line].Offset + edit.Column, Remove: edit.RemoveLength, Insert: edit.Insert))
            .ToList();

        document.UndoStack.StartUndoGroup();
        try
        {
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                (int offset, int remove, string insert) = changes[i];
                document.Replace(offset, remove, insert);
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        if (hadSelection)
        {
            int start = MapOffset(selectionStart, changes, beforeInsertion: true);
            int end = MapOffset(selectionEnd, changes);
            SelectRange(start, end - start);
        }
        else
        {
            CaretOffset = MapOffset(caret, changes);
        }

        UpdatePopup();
    }

    /// <summary>
    /// The offset in the document after the edits of a toggle, for a position that was at <paramref name="offset"/> before them. The edits are in
    /// ascending order of offset and do not overlap. A position after an edit moves by the edit's change in length; a position inside the removed
    /// text goes to the start of the removal; a position at an insertion moves past the inserted text, so that it stays on the same characters.
    /// </summary>
    /// <param name="offset">The position before the edits.</param>
    /// <param name="edits">The edits: the offset, the length removed there and the text inserted there, in ascending order of offset.</param>
    /// <param name="beforeInsertion">Whether a position at an insertion stays before the inserted text, instead of moving past it.</param>
    /// <returns>The position after the edits.</returns>
    private static int MapOffset(int offset, IReadOnlyList<(int Offset, int Remove, string Insert)> edits, bool beforeInsertion = false)
    {
        int delta = 0;
        foreach ((int at, int remove, string insert) in edits)
        {
            if (offset < at)
            {
                break;
            }

            if (offset < at + remove || (beforeInsertion && offset == at))
            {
                return at + delta;
            }

            delta += insert.Length - remove;
        }

        return offset + delta;
    }

    /// <summary>
    /// The schema of the connection changed (its names or its columns arrived, or a refresh cleared them): an open popup is re-filtered; a closed
    /// one opens in suggesting mode when the editor is shown and focused, a typed character left a pending opening that is still valid, and the
    /// completion now opens by itself. Then the columns the statement needs are asked for.
    /// </summary>
    internal void SchemaChanged()
    {
        if (_session.IsOpen)
        {
            _session.Refilter(CompletionAtCaret());
        }
        else if (Visible && HasFocus && IsPendingOpeningValid() && CompletionAtCaret() is { OpensAutomatically: true } result)
        {
            OpenSuggesting(result);
        }

        UpdatePopup();
        AskForColumns();
    }

    /// <summary>
    /// The keys of an open popup: the ones it takes are handled and true is returned. Space in suggesting mode closes the popup and returns false,
    /// so that the editor types the space.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>True when the popup took the key.</returns>
    private bool HandleOpenPopupKey(Key key)
    {
        if (key == Key.CursorUp || key == Key.CursorDown)
        {
            _session.Move(key == Key.CursorUp ? -1 : 1);
            UpdatePopup();
            return true;
        }

        if (key == Key.PageUp || key == Key.PageDown)
        {
            _session.MovePage(key == Key.PageUp ? -1 : 1);
            UpdatePopup();
            return true;
        }

        if (key == Key.Tab || key == Key.Enter)
        {
            AcceptSelected(withSpace: false);
            return true;
        }

        if (key == Key.Space)
        {
            if (_session.Mode == CompletionMode.Committing)
            {
                AcceptSelected(withSpace: true);
                return true;
            }

            _session.Close();
            UpdatePopup();
            return false;
        }

        if (key == Key.Esc)
        {
            CloseCompletion();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Whether a key types a character: a printable key without Ctrl or Alt. Enter, Tab, Backspace, Esc and the keys with a modifier do not.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>True for a printable key.</returns>
    private static bool IsTypedCharacter(Key key) => !key.IsCtrl && !key.IsAlt && key.TryGetPrintableRune(out _);

    /// <summary>
    /// Runs after the text changed. The change is a typed character when the key being handled was a printable key, and the text is one
    /// character longer than it was without the selection the key replaced: a key typed over a selection counts, as the character it types.
    /// A paste or any other change does not. The flags are cleared once they have been read.
    /// </summary>
    private void OnContentChanged()
    {
        bool typedCharacter = _keyTyped && Document?.TextLength == _lengthBeforeKey - _selectionLengthBeforeKey + 1;
        _keyTyped = false;
        _contentVersion++;
        if (!_accepting)
        {
            Sync(typedCharacter);
        }

        AskForColumns();
    }

    /// <summary>
    /// Brings the popup in line with the text and the caret: closes it when a selection is made, refilters an open one (closing it when nothing is
    /// offered), and opens a closed one in suggesting mode after a typed character when the result opens by itself. Then the popup is placed.
    /// </summary>
    /// <param name="typedCharacter">Whether the change was a typed character.</param>
    private void Sync(bool typedCharacter)
    {
        if (HasSelection)
        {
            _session.Close();
        }
        else if (_session.IsOpen)
        {
            _session.Refilter(CompletionAtCaret());
        }
        else if (typedCharacter)
        {
            if (CompletionAtCaret() is { OpensAutomatically: true } result)
            {
                OpenSuggesting(result);
            }
            else
            {
                _pendingOpening = (_contentVersion, CaretOffset);
            }
        }

        UpdatePopup();
    }

    /// <summary>Opens the popup in suggesting mode on a result, and drops the pending opening: it is no longer needed.</summary>
    /// <param name="result">The result to open on.</param>
    private void OpenSuggesting(CompletionResult result)
    {
        _pendingOpening = null;
        _session.Open(result, CompletionMode.Suggesting);
    }

    /// <summary>
    /// Whether the pending opening was made for the text and the caret as they are: no change of the text since, and the caret where the typed
    /// character left it.
    /// </summary>
    private bool IsPendingOpeningValid() => _pendingOpening is { } pending && pending.Version == _contentVersion && pending.Caret == CaretOffset;

    /// <summary>The completion at the caret, from the text, or null when there is no vocabulary or nothing is offered.</summary>
    /// <returns>The completion, or null.</returns>
    private CompletionResult? CompletionAtCaret()
    {
        if (_vocabulary is null)
        {
            return null;
        }

        return SqlCompletion.Complete(Text, CaretOffset, _vocabulary, _variables(), _schema());
    }

    /// <summary>
    /// Asks the window for the columns that the statement at the caret needs and whose columns are not loaded. Nothing is asked without a
    /// vocabulary or without a loaded schema.
    /// </summary>
    private void AskForColumns()
    {
        if (_vocabulary is null || _schema() is not { } schema)
        {
            return;
        }

        IReadOnlyList<SchemaObject> wanted = SqlCompletion.ColumnsWanted(Text, CaretOffset, _vocabulary.Dialect, schema);
        if (wanted.Count > 0)
        {
            _requestColumns(wanted);
        }
    }

    /// <summary>Inserts the selected item of the open popup, with a space when asked.</summary>
    /// <param name="withSpace">Whether a space follows the item, as Space in committing mode inserts it.</param>
    private void AcceptSelected(bool withSpace)
    {
        if (_session.IsOpen)
        {
            Accept(_session.Selected, withSpace);
        }
    }

    /// <summary>Inserts the item of a row the user clicked, when the popup is still open.</summary>
    /// <param name="index">The index of the item in the result.</param>
    private void AcceptClicked(int index)
    {
        if (_session.IsOpen)
        {
            Accept(index, withSpace: false);
        }
    }

    /// <summary>
    /// Replaces the replaced range with the item as one undo step, puts the caret after the inserted text and closes the popup. The change does
    /// not count as a typed character.
    /// </summary>
    /// <param name="index">The index of the item in the result.</param>
    /// <param name="withSpace">Whether a space is inserted after the item, in the same undo step.</param>
    private void Accept(int index, bool withSpace)
    {
        CompletionResult result = _session.Result ?? throw new InvalidOperationException("No completion is open.");
        string text = result.Items[index].Text + (withSpace ? " " : string.Empty);
        _session.Close();
        _keyTyped = false;
        TextDocument document = Document ?? throw new InvalidOperationException("The query editor has no document.");
        ClearAdditionalCarets();
        ClearSelection();
        _accepting = true;
        document.UndoStack.StartUndoGroup();
        try
        {
            document.Replace(result.Start, result.Length, text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
            _accepting = false;
        }

        CaretOffset = result.Start + text.Length;
        AskForColumns();
        UpdatePopup();
    }

    /// <summary>
    /// Shows the popup when it is open, and hides it otherwise, and places it at the caret when the caret's place is known.
    /// </summary>
    private void UpdatePopup()
    {
        CompletionResult? result = _session.Result;
        if (result is null || !Visible || !HasFocus || HasSelection)
        {
            _popup.Visible = false;
            return;
        }

        PlacePopup();
        _popup.SetNeedsDraw();
    }

    /// <summary>
    /// Places the open popup from <see cref="View.Cursor"/>'s position. The place is the row below the caret, or above it when the host has no room
    /// below; the left edge is the start of the replaced range, moved left when the popup would pass the host's right edge. Nothing is placed
    /// while the caret's position is not known yet.
    /// </summary>
    private void PlacePopup()
    {
        CompletionResult? result = _session.Result;
        if (result is null || Cursor.Position is not { } screen)
        {
            _popup.Visible = false;
            return;
        }

        Point at = _host.ScreenToViewport(screen);
        string typed = Document?.GetText(result.Start, result.Length) ?? string.Empty;
        int height = _session.VisibleRows;
        int width = Math.Min(_host.Viewport.Width, CompletionPopup.WidthFor(result.Items));
        int below = at.Y + 1;
        int above = at.Y - height;
        int y = below + height <= _host.Viewport.Height || above < 0 ? below : above;
        int x = Math.Clamp(at.X - TextWidth.Columns(typed), 0, Math.Max(0, _host.Viewport.Width - width));

        // The layout is set only when the frame changes. This runs after every draw of the editor, and assigning the same position and size
        // again made the window draw on every main-loop iteration (measured with the pty driver: about 11% of a CPU while idle with the popup
        // open), although the setters compare the values.
        var frame = new Rectangle(x, y, width, height);
        if (_popup.Frame != frame)
        {
            _popup.X = x;
            _popup.Y = y;
            _popup.Width = width;
            _popup.Height = height;
        }

        _popup.Visible = height > 0 && width > 0;
    }
}
