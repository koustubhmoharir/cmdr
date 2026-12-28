using System.Reflection;
using Shared.Core;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// A multi-line text box for the applications: the editing of <c>Terminal.Gui.Editor.Editor</c> with the behaviour the applications
/// need from a text box. The control does not indent after Enter, and it does not use tabs as spaces. Enter and every paste write the
/// line breaks as <see cref="LineBreak"/>, whatever the line breaks of the pasted text are, and a terminal paste inserts the text the
/// terminal delivered rather than the clipboard.
/// <para>
/// The control does not handle the keys of the search and replace commands (Find, Find next, Find previous, Replace and Collapse),
/// so that those keys reach the application. Tab and Shift+Tab move the focus unless <see cref="TabInserts"/> is set; then Tab inserts
/// a tab character and Shift+Tab unindents. Ctrl+Z and Ctrl+Y undo and redo, as in the editor. Ctrl+W deletes the word before the caret,
/// as Ctrl+Backspace does (the editor leaves Ctrl+W unbound; shells and readline use it for that).
/// </para>
/// <para>
/// Copies and cuts are also sent to the terminal with OSC 52 (see <see cref="Osc52"/>), so that they reach the system clipboard, which the
/// application clipboard does not when there is no desktop session. The editor's own handlers still do everything they did, and the text
/// goes to the terminal only when they report that they ran.
/// </para>
/// <para>
/// Ctrl+Left and Ctrl+Right, and Shift with them, do not cross the line breaks: at the end of a line Ctrl+Right moves to the start of the
/// next line, at the start of a line Ctrl+Left moves to the end of the line above, and otherwise the editor's word move stops at the end or
/// the start of the caret's line. The word deletes (Ctrl+Backspace, Ctrl+Delete and Ctrl+W) are not changed.
/// </para>
/// </summary>
public class TextArea : Terminal.Gui.Editor.Editor
{
    /// <summary>The line breaks that <see cref="LineBreak"/> may be set to.</summary>
    private static readonly string[] LineBreaks = ["\n", "\r\n", "\r"];

    /// <summary>The commands whose keys the control gives up, so that the keys reach the application.</summary>
    private static readonly Command[] SearchCommands =
    [
        Command.Find,
        Command.FindNext,
        Command.FindPrevious,
        Command.Replace,
        Command.Collapse,
    ];

    /// <summary>The full name of the command context payload that Terminal.Gui uses for bracketed paste. The type is internal to Terminal.Gui.</summary>
    private const string PastePayloadTypeName = "Terminal.Gui.Input.PastePayload";

    /// <summary>The name of the editor's private method that gives the caret's visible row, the coordinate of <c>Viewport.Y</c>.</summary>
    private const string CaretVisibleLineMethodName = "GetCaretVisibleLineIndex";

    private string _lineBreak = "\n";
    private bool _tabInserts;

    // The painter of MatchSource and the transformer that is installed with it, so that the editor does not cache the lines it paints.
    private readonly MatchHighlightRenderer _matchRenderer = new();
    private readonly NoChangeTransformer _matchTransformer = new();

    // Whether CenterCaretRow asked for the caret's row to be centred at the next draw with a height (see OnDrawingContent).
    private bool _centreWaiting;
    private (int Left, int Top)? _pendingViewport;

    // The leftmost view of the editor's gutter, whose caret row is coloured after it is drawn, or null before the first draw with a gutter.
    private View? _marked;

    /// <summary>The viewport position requested for the next draw, or the current position.</summary>
    public (int Left, int Top) SavedViewport => _pendingViewport ?? (Viewport.X, Viewport.Y);

    /// <summary>Restores a viewport position once the editor has a layout.</summary>
    public void RestoreViewport(int left, int top)
    {
        _centreWaiting = false;
        _pendingViewport = (Math.Max(0, left), Math.Max(0, top));
        SetNeedsDraw();
    }

    /// <summary>
    /// Writes a raw control sequence to the terminal, which is how a copy reaches the system clipboard. When null, the application driver's
    /// <c>WriteRaw</c> is used. A test sets it to read what would be written.
    /// </summary>
    public Action<string>? WriteRaw { get; set; }

    /// <summary>
    /// Raised instead of sending a copy or cut whose text is over <see cref="Osc52.MaxBytes"/>. The text is not sent, and the editor's
    /// own handler has already run, so the application clipboard holds the text.
    /// </summary>
    public event Action? CopyTooLarge;

    /// <summary>
    /// Creates an empty text box. Auto-indent is off, tabs are kept as tab characters, the search keys are unbound, and Tab moves the focus.
    /// </summary>
    public TextArea()
    {
        CaretChanged += (_, _) => _pendingViewport = null;
        IndentationStrategy = null;
        ConvertTabsToSpaces = false;

        // A tab is drawn to the next multiple of the indentation size; 4 is the editor's default, set here so the applications keep it.
        IndentationSize = 4;

        // The editor binds a context menu key of its own; only the shared one opens the menu (see OnKeyDown).
        foreach (Command command in SearchCommands.Append(Command.Context))
        {
            foreach (Key key in KeyBindings.GetAllFromCommands(command))
            {
                KeyBindings.Remove(key);
            }
        }

        KeyBindings.Add(Key.W.WithCtrl, Command.KillWordLeft);

        // The palette's key reaches the application (see AppLook.SetSharedKeys).
        KeyBindings.Remove(CommandPalette.OpenKey);

        AddCommand(Command.NewLine, InsertLineBreak);
        AddCommand(Command.Paste, Paste);
        ApplyTabBinding();

        WrapCopy(Command.Copy);
        WrapCopy(Command.Cut);
        WrapKill(Command.CutToEndOfLine);
        WrapKill(Command.CutToStartOfLine);
        WrapWordMove(Command.WordLeft, forward: false);
        WrapWordMove(Command.WordRight, forward: true);
        WrapWordMove(Command.WordLeftExtend, forward: false);
        WrapWordMove(Command.WordRightExtend, forward: true);
    }

    /// <summary>The shared context menu key opens the menu at the caret.</summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == PopoverMenu.DefaultKey && ContextMenu is not null)
        {
            var point = Cursor.Position ?? ViewportToScreen(System.Drawing.Point.Empty);
            InvokeCommand(Command.Context);
            ContextMenu?.SetPosition(point);
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>
    /// Wraps the editor's handler for a copy or a cut, so that the selected text is also sent to the terminal when the handler ran. The text
    /// is read before the handler runs, because a cut removes it. A cut in a read-only box is not sent: the editor's handler reports that it
    /// ran but neither removes nor copies the text there, so sending it would put on the system clipboard what the application clipboard lacks.
    /// </summary>
    /// <param name="command">The command: <see cref="Command.Copy"/> or <see cref="Command.Cut"/>.</param>
    private void WrapCopy(Command command)
    {
        CommandImplementation original = TextFieldCopy.GetRegisteredCommand(this, command);
        AddCommand(command, ctx =>
        {
            string text = command == Command.Cut && ReadOnly ? string.Empty : SelectedText;
            bool? result = original(ctx);
            if (result == true && text.Length > 0)
            {
                SendToTerminal(text);
            }

            return result;
        });
    }

    /// <summary>
    /// Wraps the editor's handler for a kill (cut to the end or the start of the line), so that the clipboard's text is sent to the terminal
    /// when the handler ran. A kill appends or prepends to the clipboard, so what is sent is the clipboard after the kill. A kill in a
    /// read-only box is not sent, as a cut is not (see <see cref="WrapCopy"/>).
    /// </summary>
    /// <param name="command">The command: <see cref="Command.CutToEndOfLine"/> or <see cref="Command.CutToStartOfLine"/>.</param>
    private void WrapKill(Command command)
    {
        CommandImplementation original = TextFieldCopy.GetRegisteredCommand(this, command);
        AddCommand(command, ctx =>
        {
            bool readOnly = ReadOnly;
            bool? result = original(ctx);
            if (result == true && !readOnly && App?.Clipboard is { } clipboard && clipboard.TryGetClipboardData(out string text) && text.Length > 0)
            {
                SendToTerminal(text);
            }

            return result;
        });
    }

    /// <summary>
    /// Wraps the editor's handler for a word move, so that the move does not cross the line breaks. At the end of the caret's line, a
    /// rightward move goes to the start of the next line; at the start of the line, a leftward move goes to the end of the line above;
    /// there is no line to go to at the ends of the document, so nothing moves. Otherwise the editor's handler runs and the caret is
    /// clamped to the caret's line. The handler runs first, so that the extend commands set the selection anchor as the editor does, and
    /// the caret is then placed at the target.
    /// </summary>
    /// <param name="command">The command: <see cref="Command.WordLeft"/>, <see cref="Command.WordRight"/> or their extend variants.</param>
    /// <param name="forward">True for the rightward commands, false for the leftward ones.</param>
    private void WrapWordMove(Command command, bool forward)
    {
        CommandImplementation original = TextFieldCopy.GetRegisteredCommand(this, command);
        AddCommand(command, ctx =>
        {
            if (Document is not { } document)
            {
                return original(ctx);
            }

            DocumentLine line = document.GetLineByOffset(CaretOffset);
            bool atLineEnd = forward && CaretOffset == line.EndOffset;
            bool atLineStart = !forward && CaretOffset == line.Offset;
            bool? result = original(ctx);

            int target;
            if (atLineEnd && line.NextLine is { } next)
            {
                target = next.Offset;
            }
            else if (atLineStart && line.PreviousLine is { } previous)
            {
                target = previous.EndOffset;
            }
            else
            {
                target = forward ? Math.Min(CaretOffset, line.EndOffset) : Math.Max(CaretOffset, line.Offset);
            }

            if (CaretOffset != target)
            {
                CaretOffset = target;
            }

            return result;
        });
    }

    /// <summary>
    /// Sends the text to the terminal as OSC 52, through <see cref="WriteRaw"/> or else the application driver. Text over
    /// <see cref="Osc52.MaxBytes"/> is not sent; <see cref="CopyTooLarge"/> is raised instead.
    /// </summary>
    /// <param name="text">The text to copy.</param>
    private void SendToTerminal(string text)
    {
        if (!Osc52.Fits(text))
        {
            CopyTooLarge?.Invoke();
            return;
        }

        Action<string> write = WriteRaw ?? (sequence => App?.Driver?.WriteRaw(sequence));
        write(Osc52.Build(text));
    }

    /// <summary>
    /// Whether Tab inserts a tab character. When false, Tab and Shift+Tab are not bound by the control, so they move the focus.
    /// When true, Tab inserts a tab character, and Shift+Tab still unindents. Can be changed at any time.
    /// </summary>
    public bool TabInserts
    {
        get => _tabInserts;
        set
        {
            _tabInserts = value;
            ApplyTabBinding();
        }
    }

    /// <summary>
    /// The text of a line break: <c>"\n"</c> (the default), <c>"\r\n"</c> or <c>"\r"</c>. Enter inserts it, and every paste writes each
    /// line break of the pasted text as it. Text already in the box keeps its line breaks.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    /// <exception cref="ArgumentException">The value is not <c>"\n"</c>, <c>"\r\n"</c> or <c>"\r"</c>.</exception>
    public string LineBreak
    {
        get => _lineBreak;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!LineBreaks.Contains(value))
            {
                throw new ArgumentException("The line break must be \"\\n\", \"\\r\\n\" or \"\\r\".", nameof(value));
            }

            _lineBreak = value;
        }
    }

    /// <summary>
    /// The matches to paint in the box, or null for none. While it is set, every visible part of a match is drawn in <see cref="SearchColors.Match"/>,
    /// and the match that is the selection in <see cref="SearchColors.Active"/> (see <see cref="MatchHighlightRenderer"/>). Setting it redraws the box.
    /// The list is read at each draw, so it is kept cached by its owner for an unchanged text. Setting it to null removes the highlights at once.
    /// </summary>
    public Func<IReadOnlyList<SearchMatch>>? MatchSource
    {
        get => _matchRenderer.Source;
        set
        {
            _matchRenderer.Source = value;
            if (value is null)
            {
                BackgroundRenderers.Remove(_matchRenderer);
                LineTransformers.Remove(_matchTransformer);
            }
            else
            {
                if (!BackgroundRenderers.Contains(_matchRenderer))
                {
                    BackgroundRenderers.Add(_matchRenderer);
                }

                // The transformer keeps the editor from caching the lines it draws, which would keep the highlights when the matches go away.
                if (!LineTransformers.Contains(_matchTransformer))
                {
                    LineTransformers.Add(_matchTransformer);
                }
            }

            SetNeedsDraw();
        }
    }

    /// <summary>
    /// Loads the text as the text of a newly opened file. When the text differs from the text in the box, the text is set and
    /// the undo history is cleared, so that an undo cannot bring back the text the box had before the load. When it is the same, the text and
    /// the undo history are left as they are, and no change is raised. In both cases the caret goes to the start of the text, with no
    /// selection and no extra carets, and the view is scrolled to the top left.
    /// </summary>
    /// <param name="text">The text to load.</param>
    /// <exception cref="ArgumentNullException">The text is null.</exception>
    public void LoadText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        TextDocument document = Document ?? throw new InvalidOperationException("The text area has no document.");
        if (text != Text)
        {
            Text = text;
            document.UndoStack.ClearAll();
        }

        ClearAdditionalCarets();
        ClearSelection();
        CaretOffset = 0;
        _centreWaiting = false;
        _pendingViewport = null;
        if (Viewport.X != 0 || Viewport.Y != 0)
        {
            Viewport = Viewport with { X = 0, Y = 0 };
        }
    }

    /// <summary>
    /// The index of the caret's visible row: the row the caret is on among the rows the editor shows, so a wrapped line and a folded section count
    /// as the editor draws them. It is the coordinate of <c>Viewport.Y</c>. Terminal.Gui.Editor does not give it in its public API, so it is read
    /// through the editor's private method <see cref="CaretVisibleLineMethodName"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The method cannot be found, or does not return an integer.</exception>
    public int CaretVisibleRow
    {
        get
        {
            MethodInfo method = typeof(Editor).GetMethod(CaretVisibleLineMethodName, BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException($"Terminal.Gui.Editor no longer has the method '{CaretVisibleLineMethodName}', so the caret's row is unknown.");
            return method.Invoke(this, null) is int row
                ? row
                : throw new InvalidOperationException($"The method '{CaretVisibleLineMethodName}' of the editor does not return an integer.");
        }
    }

    /// <summary>
    /// Shows the caret's row in the middle of the rows of the text, as far as the text allows: the top row moves so that the caret's row is in the
    /// middle, and never past either end of the text. The move is made at the next draw that has a height, after the layout, so that a search bar
    /// opened just before it takes its row first. The request is not dropped by a caret move made before that draw: several moves in one batch,
    /// before the first draw, end with the last caret's row in the middle, so a match that a later move reached on the same row is not left at the edge.
    /// The request is consumed by that draw, so a later move of the caret does not centre.
    /// </summary>
    public void CenterCaretRow()
    {
        _pendingViewport = null;
        _centreWaiting = true;
        SetNeedsDraw();
    }

    /// <summary>
    /// Whether a <see cref="CenterCaretRow"/> request waits for the next draw with a height. A search that moves the caret several times before the
    /// draw uses it to see that the request is still due.
    /// </summary>
    public bool CentreWaiting => _centreWaiting;

    /// <summary>Makes the request of <see cref="CenterCaretRow"/> once the box has a height: the caret's row at that draw is centred.</summary>
    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        SyncGutterMark();
        if (_pendingViewport is { } saved && Viewport.Height > 0 && Viewport.Width > 0)
        {
            _pendingViewport = null;
            Viewport = Viewport with
            {
                X = WordWrap ? 0 : Math.Clamp(saved.Left, 0, Math.Max(0, GetContentWidth() - Viewport.Width)),
                Y = Math.Clamp(saved.Top, 0, Math.Max(0, GetContentHeight() - Viewport.Height))
            };
        }

        if (_centreWaiting && Viewport.Height > 0)
        {
            _centreWaiting = false;
            int rows = Viewport.Height;
            int top = Math.Clamp(CaretVisibleRow - rows / 2, 0, Math.Max(0, GetContentHeight() - rows));
            if (top != Viewport.Y)
            {
                Viewport = Viewport with { Y = top };
            }
        }

        return base.OnDrawingContent(context);
    }

    // Follows the leftmost view of the editor's gutter, the line numbers or else the folds, and draws it again at every draw of the box, so that
    // the row the caret has left loses its colour.
    private void SyncGutterMark()
    {
        View? marked = Padding.GetOrCreateView().SubViews.OfType<Gutter>().FirstOrDefault()?.SubViews
            .Where(view => view.Visible)
            .MinBy(view => view.Frame.X);
        if (!ReferenceEquals(marked, _marked))
        {
            if (_marked is not null)
            {
                _marked.DrawComplete -= MarkCaretRow;
            }

            _marked = marked;
            if (marked is not null)
            {
                marked.DrawComplete += MarkCaretRow;
            }
        }

        marked?.SetNeedsDraw();
    }

    /// <summary>
    /// Colours the number, or the fold glyph when there are no numbers, on the caret's row, right after the editor's own view has drawn it: the
    /// cells are drawn again as they are, with <see cref="CurrentLineMark.Attribute"/>. The last column of the view is a gap, and keeps its background.
    /// </summary>
    private void MarkCaretRow(object? sender, DrawEventArgs e)
    {
        int row = CaretVisibleRow - Viewport.Y;
        if (sender is not View view || !ReferenceEquals(view, _marked) || row < 0 || row >= view.Viewport.Height
            || view.App?.Driver?.Contents is not { } cells)
        {
            return;
        }

        System.Drawing.Point start = view.ViewportToScreen(new System.Drawing.Point(0, row));
        if (start.Y < 0 || start.Y >= cells.GetLength(0))
        {
            return;
        }

        view.SetAttribute(CurrentLineMark.Attribute);
        for (int x = 0; x < view.Viewport.Width - 1; x++)
        {
            int column = start.X + x;
            if (column >= 0 && column < cells.GetLength(1))
            {
                view.Move(x, row);
                view.AddStr(cells[start.Y, column].Grapheme);
            }
        }
    }

    /// <summary>
    /// Binds Tab to inserting a tab character and Shift+Tab to unindenting when <see cref="TabInserts"/> is set. Otherwise both keys are
    /// unbound, so that they reach the focus navigation of the application.
    /// </summary>
    private void ApplyTabBinding()
    {
        KeyBindings.Remove(Key.Tab);
        KeyBindings.Remove(Key.Tab.WithShift);
        if (TabInserts)
        {
            KeyBindings.Add(Key.Tab, Command.InsertTab);
            KeyBindings.Add(Key.Tab.WithShift, Command.Unindent);
        }
    }

    /// <summary>
    /// The Enter command: replaces the selection, if there is one, with <see cref="LineBreak"/>, as one undo step. Does nothing when the
    /// box is read-only, and the key is still handled so that it does not move the focus.
    /// </summary>
    /// <param name="ctx">The command context. Not used.</param>
    /// <returns>Always true.</returns>
    private bool? InsertLineBreak(ICommandContext? ctx)
    {
        if (!ReadOnly)
        {
            InsertText(LineBreak);
        }

        return true;
    }

    /// <summary>
    /// The Paste command, for both the paste keys and the terminal's bracketed paste. The text is the terminal's payload when the terminal
    /// delivered one, and the clipboard otherwise. The text is sanitized as the view base does, and then each line break is written as
    /// <see cref="LineBreak"/>. The insertion replaces the selection, as one undo step. The view base's <c>Pasting</c> and <c>Pasted</c>
    /// events are not raised: the base handler that raises them is private, and nothing in the applications listens to them.
    /// </summary>
    /// <param name="ctx">The command context, whose value is the terminal's payload for a bracketed paste.</param>
    /// <returns>
    /// False when there was nothing to paste; true otherwise, including when the box is read-only and nothing changed.
    /// </returns>
    private bool? Paste(ICommandContext? ctx)
    {
        if (!Enabled)
        {
            return false;
        }

        if (ReadOnly)
        {
            return true;
        }

        string? raw = TryGetPayloadText(ctx, out string? payload) ? payload : App?.Clipboard?.GetClipboardData();
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        string sanitized = OnSanitizingPaste(raw);
        if (string.IsNullOrEmpty(sanitized))
        {
            return false;
        }

        InsertText(TextUtilities.NormalizeNewLines(sanitized, LineBreak));
        return true;
    }

    /// <summary>
    /// Replaces the selection with the text, or inserts it at the caret when there is no selection. It is one undo step, and the caret
    /// is left after the text. Any extra carets are removed first, so that the text is inserted once.
    /// </summary>
    /// <param name="text">The text to insert.</param>
    private void InsertText(string text)
    {
        ClearAdditionalCarets();
        int start = HasSelection ? SelectionStart : CaretOffset;
        int length = HasSelection ? SelectionLength : 0;
        TextDocument document = Document ?? throw new InvalidOperationException("The text area has no document.");
        document.UndoStack.StartUndoGroup();
        try
        {
            ClearSelection();
            document.Replace(start, length, text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        CaretOffset = start + text.Length;
    }

    /// <summary>
    /// Reads the text of the terminal's bracketed-paste payload from a command context. Terminal.Gui keeps the payload in an internal type,
    /// so it is read by reflection, by the type's full name and its <c>Text</c> property. Keyboard paste has no payload, and the caller uses
    /// the clipboard then. The paste tests fail if Terminal.Gui renames the type.
    /// </summary>
    /// <param name="ctx">The command context.</param>
    /// <param name="text">The payload's text when there is a payload; otherwise null.</param>
    /// <returns>True when the context carries a bracketed-paste payload.</returns>
    private static bool TryGetPayloadText(ICommandContext? ctx, out string? text)
    {
        object? value = ctx?.Value;
        if (value is null || value.GetType().FullName != PastePayloadTypeName)
        {
            text = null;
            return false;
        }

        PropertyInfo? property = value.GetType().GetProperty("Text", BindingFlags.Public | BindingFlags.Instance);
        text = property?.GetValue(value) as string;
        return true;
    }

    /// <summary>
    /// Scrolls the viewport by one visible row, and leaves the caret and the selection where they are. Nothing changes when the viewport is
    /// already at an end of the content, or when the caret's row would leave the viewport after the scroll. The caret's row is the visible
    /// line index less the viewport's top, so the index is the one the editor scrolls by (wrapped rows and folds included).
    /// </summary>
    /// <param name="delta">The rows to scroll: 1 moves the top row down (the content up), -1 moves it up.</param>
    public void ScrollRow(int delta)
    {
        _pendingViewport = null;
        int target = Viewport.Y + delta;
        int maxTop = Math.Max(0, GetContentHeight() - Viewport.Height);
        if (target < 0 || target > maxTop)
        {
            return;
        }

        // The rows move with the top, so the caret's row after the scroll is its row before it, less the delta.
        int row = CaretVisibleRow - target;
        if (row < 0 || row >= Viewport.Height)
        {
            return;
        }

        // The base's ScrollVertical does not clamp, so the ends are checked above.
        ScrollVertical(delta);
        SetNeedsDraw();
    }
}
