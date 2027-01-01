using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Tui;

namespace Scratchpad.Tui;

/// <summary>
/// The context menu, which the right button and F10 open. It has only what acts on the place under the pointer or the cursor:
/// never the moves of the cursor, a block or an edge, Save, Browse files, Outline, Close or Quit. Empty groups are left out.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>Opens the context menu beside the cursor, at its place on the screen.</summary>
    private void ShowContextMenuAtCursor()
    {
        ClearMessage();
        System.Drawing.Point at = _view.CursorScreenPosition;
        ShowContextMenu(new System.Drawing.Rectangle(at, new System.Drawing.Size(1, 1)));
    }

    private void ShowContextMenu(System.Drawing.Rectangle anchor) => CommandPalette.ShowContext(Ui, anchor, MenuGroups());

    /// <summary>
    /// The groups of the context menu for the cursor's place, in order. The key texts are those of the palette where the key does
    /// the same there; inside a text, the keys that act on the whole item or cell have no text.
    /// </summary>
    internal IReadOnlyList<PaletteCommand>[] MenuGroups()
    {
        PadCursor cursor = _editor.Cursor;
        bool inText = cursor is TextCursor;
        bool inItem = cursor is TextCursor { Place.Kind: TextPlaceKind.Item };
        bool inCell = cursor is TextCursor { Place.Kind: TextPlaceKind.Cell };
        int? id = (cursor as BlockBoundCursor)?.Block;
        PadBlock? block = _editor.Pad.Blocks.FirstOrDefault(entry => entry.Id == id);
        bool fitted = block is { } sized && (sized.Width is not null || sized.Height is not null);
        bool copies = !string.IsNullOrEmpty(_editor.CopyText());
        string wholeKey(string key) => inText ? string.Empty : key;

        var groups = new List<IReadOnlyList<PaletteCommand>>();
        void Group(params PaletteCommand?[] commands)
        {
            var group = commands.OfType<PaletteCommand>().ToList();
            if (group.Count > 0)
            {
                groups.Add(group);
            }
        }

        // The copies, and what goes with them in the same group: the paste and the edits of the selection.
        void Copies(bool cut, params PaletteCommand?[] with) => Group(
            [cut && copies ? CutCommand() : null, copies ? CopyTextCommand() : null, copies ? CopySourceCommand() : null, .. with]);

        void Formats() => Group(BoldCommand(), ItalicCommand(), InlineCodeCommand(), TextColorCommand(), inText ? SourceCommand() : null);

        void UndoRedo() => Group(_editor.CanUndo ? UndoCommand() : null, _editor.CanRedo ? RedoCommand() : null);

        if (cursor is CanvasCursor)
        {
            Group(NewBlockCommand("New text", _editor.NewText), NewBlockCommand("New list", _editor.NewList),
                NewBlockCommand("New grid", _editor.NewGrid));
            Group(PasteCommand());
            UndoRedo();
        }
        else if (cursor is EdgeCursor or OnBlockCursor)
        {
            bool onBlock = cursor is OnBlockCursor;
            Copies(cut: onBlock);
            if (onBlock)
            {
                Group(CaptionCommand(), fitted ? FitToContentCommand() : null,
                    block is GridBlock { Rows.Length: 0 } ? EmptyGridRowCommand() : null);
                Group(RemoveBlockCommand());
            }
            else
            {
                Group(_editor.CanFitEdge ? FitEdgeCommand() : null);
            }

            UndoRedo();
        }
        else if (cursor is ItemCursor || inItem)
        {
            Copies(cut: true, inItem ? PasteCommand() : null);
            Group(FollowLinkCommand());
            Formats();
            Group(NewItemCommand(above: true, wholeKey("Alt+⇧;")), NewItemCommand(above: false, wholeKey("Alt+;")),
                LevelInCommand(), LevelOutCommand(), MoveItemCommand(down: false, wholeKey("Alt+↑")),
                MoveItemCommand(down: true, wholeKey("Alt+↓")), RemoveItemCommand(wholeKey("Del")));
            Group(CaptionCommand(), fitted ? FitToContentCommand() : null);
            UndoRedo();
        }
        else if (cursor is GridCursor || inCell)
        {
            Copies(cut: true, PasteCommand(), ClearCellsCommand(wholeKey("Del")));
            Group(FollowLinkCommand());
            Formats();
            Group(NewRowCommand(above: true), NewRowCommand(above: false), DuplicateRowsCommand(),
                MoveRowCommand(down: false, wholeKey("Alt+↑")), MoveRowCommand(down: true, wholeKey("Alt+↓")),
                RemoveRowCommand(inCell ? string.Empty : "Alt+Del"));
            Group(NewColumnCommand(left: true), NewColumnCommand(left: false), ColumnWidthCommand(),
                MoveColumnCommand(right: false, wholeKey("Alt+←")), MoveColumnCommand(right: true, wholeKey("Alt+→")),
                RemoveColumnCommand(inCell ? string.Empty : "^Del"));
            Group(HeaderRowCommand(), CaptionCommand(), fitted ? FitToContentCommand() : null);
            UndoRedo();
        }
        else if (inText)
        {
            Copies(cut: true, PasteCommand(), SelectAllCommand());
            Group(FollowLinkCommand());
            Formats();
            Group(CaptionCommand(), fitted ? FitToContentCommand() : null);
            UndoRedo();
        }

        if (_host is IEditorHostFilePath)
        {
            Group(IEditorHostFilePath.Command(() => (_host as IEditorHostFilePath)?.ShowFilePathMenu()));
        }

        return groups.ToArray();
    }
}
