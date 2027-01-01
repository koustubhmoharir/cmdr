using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>
/// The keys of the canvas and the clipboard. A key of the editor is taken also where it does nothing, so that it does not move
/// the focus; every other key goes on to the workspace.
/// </summary>
internal sealed partial class PadWindow
{
    internal static readonly Key OutlineKey = Key.O.WithAlt;

    /// <summary>A new block, or an item or grid row below. In a grid Alt is for rows and Ctrl for columns.</summary>
    internal static readonly Key NewKey = InsertKeys.Row;

    /// <summary>A new item or grid row above.</summary>
    internal static readonly Key NewAboveKey = InsertKeys.RowAbove;

    internal static readonly Key NewColumnKey = InsertKeys.Column;
    internal static readonly Key NewColumnLeftKey = InsertKeys.ColumnLeft;
    internal static readonly Key RemoveRowKey = Key.Delete.WithAlt;

    /// <summary>Removes the selected columns on a grid cell; inside a text it deletes a word.</summary>
    internal static readonly Key RemoveColumnKey = Key.Delete.WithCtrl;

    internal static readonly Key BoldKey = Key.B.WithCtrl;
    internal static readonly Key ItalicKey = Key.I.WithCtrl;

    /// <summary>The key that writes inline code, as mdedit's <see cref="MainWindow.InlineCodeKey"/>. It is declared here for the key table.</summary>
    internal static readonly Key InlineCodeKey = new Key('\'').WithCtrl;

    /// <summary>The menu of colours for text.</summary>
    internal static readonly Key ColorKey = Key.B.WithAlt;

    /// <summary>Ctrl+D: copies the selected rows of a grid, or the row of the cell, below them.</summary>
    internal static readonly Key DuplicateKey = Key.D.WithCtrl;

    /// <summary>Alt+C: copies the source, where Ctrl+C copies the text as it is shown.</summary>
    internal static readonly Key CopySourceKey = Key.C.WithAlt;

    /// <summary>F10: the context menu at the cursor.</summary>
    internal static readonly Key ContextMenuKey = Key.F10;

    /// <summary>The message when a new block is asked for where there is something.</summary>
    internal const string NotEmptyPlace = "Not on an empty place";

    internal const string Copied = "Copied";
    internal const string NothingToCopy = "Nothing to copy";
    internal const string NothingToCut = "Nothing to cut";
    internal const string TooLargeForPad = PadEditor.TooLarge;
    internal const string PasteRefused = "Nothing was pasted: it goes on an empty place, on a grid cell or inside a text";

    // The cells that an arrow goes on the canvas while it is held down.
    private const int HeldColumns = 4;
    private const int HeldRows = 2;

    private static readonly (Key Key, PadDirection Direction)[] Arrows =
    [
        (Key.CursorLeft, PadDirection.Left),
        (Key.CursorRight, PadDirection.Right),
        (Key.CursorUp, PadDirection.Up),
        (Key.CursorDown, PadDirection.Down),
    ];

    /// <summary>
    /// Whether the terminal tells a key that is held down from one that is pressed again (the kitty keyboard protocol does).
    /// A test sets it.
    /// </summary>
    internal bool? ReportsHeldKeys { get; set; }

    private bool TellsHeldKeys => ReportsHeldKeys
        ?? App?.Driver?.KittyKeyboardCapabilities?.Flags.HasFlag(KittyKeyboardFlags.ReportEventTypes) == true;

    private bool HandleKey(Key key)
    {
        ClearMessage();
        key = InsertKeys.Read(key);
        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        if (key == ContextMenuKey)
        {
            ShowContextMenuAtCursor();
            return true;
        }

        if (HandleSearchKey(key))
        {
            return true;
        }

        if (HandleArrow(key) || HandleTravel(key) || HandleEditing(key))
        {
            return true;
        }

        if (!RenderedView.IsTyping(key))
        {
            return false;
        }

        if (!_editor.Type(key.AsRune.ToString()) && _editor.Cursor is TextCursor or CanvasCursor or GridCursor)
        {
            ShowMessage(_editor.LastEditError ?? TooLargeForPad, error: true);
        }

        return true;
    }

    private bool HandleArrow(Key key)
    {
        foreach ((Key arrow, PadDirection direction) in Arrows)
        {
            if (key == arrow)
            {
                // Where the terminal does not tell, every arrow is a fast one, and Alt is for the single cell.
                bool fast = key.EventType == KeyEventType.Repeat || !TellsHeldKeys;
                bool sideways = direction is PadDirection.Left or PadDirection.Right;
                _editor.Move(direction, cells: !fast ? 1 : sideways ? HeldColumns : HeldRows);
            }
            else if (key == arrow.WithAlt && _editor.Cursor is CanvasCursor && !TellsHeldKeys)
            {
                _editor.Move(direction);
            }
            else if (key == arrow.WithShift)
            {
                _editor.Move(direction, extend: true);
            }
            else if (key == arrow.WithAlt)
            {
                _editor.Rearrange(direction);
            }
            else if (key == arrow.WithCtrl || key == arrow.WithCtrl.WithShift)
            {
                Jump(direction, key.IsShift);
            }
            else
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private void Jump(PadDirection direction, bool extend)
    {
        if (_editor.Jump(direction, extend))
        {
            _view.Follow(wholeBlock: _editor.Cursor is not TextCursor);
        }
    }

    private bool HandleTravel(Key key)
    {
        bool shift = key.IsShift;
        Key bare = shift ? key.NoShift : key;
        if (bare == Key.Home)
        {
            _editor.Home(shift);
        }
        else if (bare == Key.End)
        {
            _editor.End(shift);
        }
        else if (bare == Key.Home.WithCtrl)
        {
            _editor.ToStart(shift);
        }
        else if (bare == Key.End.WithCtrl)
        {
            _editor.ToEnd(shift);
        }
        else if (bare == Key.PageUp)
        {
            _editor.PageUp(shift);
        }
        else if (bare == Key.PageDown)
        {
            _editor.PageDown(shift);
        }
        else if (bare == Key.Tab)
        {
            NextBlockOrLevel(shift);
        }
        else
        {
            return false;
        }

        return true;
    }

    private void NextBlockOrLevel(bool back)
    {
        bool between = _editor.Cursor is CanvasCursor or EdgeCursor or OnBlockCursor;
        if (_editor.Tab(back) && between)
        {
            _view.Follow(wholeBlock: true);
        }
    }

    private bool HandleEditing(Key key)
    {
        if (key == Key.Enter)
        {
            _editor.Enter();
        }
        else if (key == Key.Enter.WithShift)
        {
            // On an edge there is no line to make, so the key fits the block to its content.
            if (_editor.Cursor is EdgeCursor)
            {
                _editor.FitEdge();
            }
            else
            {
                _editor.NewLine();
            }
        }
        else if (IsFollowKey(key))
        {
            FollowAtCursor();
        }
        else if (key == Key.Esc)
        {
            _editor.Esc();
        }
        else if (key == NewKey)
        {
            Insert();
        }
        else if (key == NewAboveKey)
        {
            _editor.Insert(above: true);
        }
        else if (key == NewColumnKey || key == NewColumnLeftKey)
        {
            _editor.InsertColumn(left: key == NewColumnLeftKey);
        }
        else if (key == ItalicKey)
        {
            Format(_editor.ToggleItalic);
        }
        else if (key == BoldKey)
        {
            Format(_editor.ToggleBold);
        }
        else if (key == InlineCodeKey)
        {
            WriteInlineCode();
        }
        else if (key == Key.E.WithAlt && _editor.Cursor is TextCursor)
        {
            _editor.ToggleSource();
        }
        else if (key == ColorKey)
        {
            ShowColorMenu();
        }
        else if (key == Key.Delete)
        {
            _editor.Delete();
        }
        else if (key == Key.Backspace)
        {
            _editor.Backspace();
        }
        else if (key == Key.Backspace.WithCtrl || key == Key.W.WithCtrl)
        {
            _editor.DeleteWordLeft();
        }
        else if (key == RemoveColumnKey && _editor.Cursor is GridCursor)
        {
            _editor.RemoveColumn();
        }
        else if (key == Key.Delete.WithCtrl)
        {
            _editor.DeleteWordRight();
        }
        else if (key == RemoveRowKey)
        {
            // Not from inside a text, where Ctrl+Delete is about a word.
            if (_editor.Cursor is GridCursor)
            {
                _editor.RemoveRow();
            }
        }
        else if (key == Key.A.WithCtrl)
        {
            _editor.SelectAll();
        }
        else if (key == Key.Z.WithCtrl)
        {
            _editor.Undo();
        }
        else if (key == Key.Y.WithCtrl)
        {
            _editor.Redo();
        }
        else if (key == Key.C.WithCtrl)
        {
            CopyTo(source: false);
        }
        else if (key == CopySourceKey)
        {
            CopyTo(source: true);
        }
        else if (key == DuplicateKey && _editor.Cursor is GridCursor or TextCursor { Place.Kind: TextPlaceKind.Cell })
        {
            DuplicateRows();
        }
        else if (key == Key.X.WithCtrl)
        {
            Cut();
        }
        else if (key == Key.V.WithCtrl)
        {
            PasteFromClipboard();
        }
        else if (key == Key.F2)
        {
            EditCaption();
        }
        else if (key == OutlineKey)
        {
            ShowOutline();
        }
        else
        {
            return false;
        }

        return true;
    }

    private void Format(Func<string?> format)
    {
        if (format() is { } message)
        {
            ShowMessage(message, error: true);
        }
    }

    private void Insert()
    {
        if (_editor.Cursor is CanvasCursor)
        {
            ShowNewBlockMenu();
        }
        else if (!_editor.Insert() && _editor.Cursor is EdgeCursor or OnBlockCursor)
        {
            ShowMessage(NotEmptyPlace, error: true);
        }
    }

    // Ctrl+C copies the text as it is shown, Alt+C the source.
    private void CopyTo(bool source)
    {
        string? text = source ? _editor.CopySource() : _editor.CopyText();
        if (string.IsNullOrEmpty(text))
        {
            ShowMessage(NothingToCopy, error: true);
        }
        else if (ToClipboard(text))
        {
            ShowMessage(Copied, error: false);
        }
    }

    // Nothing is cut that cannot be copied.
    private void Cut()
    {
        string? text = _editor.CopySource();
        if (text is not null && !Osc52.Fits(text))
        {
            ShowMessage(MainWindow.TooLargeToCopy, error: true);
        }
        else if (_editor.Cut() is { } cut)
        {
            ToClipboard(cut);
        }
        else
        {
            ShowMessage(NothingToCut, error: true);
        }
    }

    private void DuplicateRows()
    {
        if (!_editor.DuplicateRows())
        {
            ShowMessage(_editor.LastEditError ?? TooLargeForPad, error: true);
        }
    }

    private bool ToClipboard(string text)
    {
        if (!Osc52.Fits(text))
        {
            ShowMessage(MainWindow.TooLargeToCopy, error: true);
            return false;
        }

        WriteRaw(Osc52.Build(text));
        AppClipboard.Write(Ui, text);
        return true;
    }

    private void PasteFromClipboard()
    {
        if (!AppClipboard.TryRead(Ui, out string text))
        {
            ShowMessage(MainWindow.ClipboardUnavailable, error: true);
            return;
        }

        PasteText(_view.Sanitize(text));
    }

    private void PasteText(string text)
    {
        if (text.Length == 0)
        {
            ShowMessage(MainWindow.NothingToPaste, error: true);
        }
        else if (!_editor.Paste(text))
        {
            ShowMessage(_editor.Cursor is TextCursor or CanvasCursor or GridCursor ? TooLargeForPad : PasteRefused, error: true);
        }
    }
}
