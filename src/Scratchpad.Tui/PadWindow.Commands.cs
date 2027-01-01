using Mdedit.Tui;
using System.Globalization;
using Mdedit.Core.Editing;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>The command palette, the menu of new blocks, the dialog for a column width, and the outline.</summary>
internal sealed partial class PadWindow
{
    internal const string NoCaptions = "No captions";

    private const string WidthTitle = "Column width";

    internal static readonly string WidthRule =
        $"A column width is a whole number from 1 to {PadLimits.MaxSize}, or empty for as wide as its text.";

    private void ShowPalette() => CommandPalette.Show(Ui, Commands());

    /// <summary>The commands of the palette: those that do something where the cursor is, and new blocks everywhere.</summary>
    internal IReadOnlyList<PaletteCommand> Commands()
    {
        PadCursor cursor = _editor.Cursor;
        var commands = new List<PaletteCommand>();
        void Add(string name, Action action, string key = "") => commands.Add(new PaletteCommand(name, action, key));

        var text = cursor as TextCursor;
        bool inItem = text is { Place.Kind: TextPlaceKind.Item };
        bool inCell = text is { Place.Kind: TextPlaceKind.Cell };
        int? id = (cursor as BlockBoundCursor)?.Block;
        PadBlock? block = _editor.Pad.Blocks.FirstOrDefault(entry => entry.Id == id);

        switch (cursor)
        {
            case EdgeCursor edge:
                Add("Onto the block", () => _editor.Enter(), "Enter");
                PadEdges edges = _editor.Layout.Block(edge.Block)!.Rect.EdgesAt(edge.Cell);
                if ((edges & (PadEdges.Left | PadEdges.Right)) != 0)
                {
                    Add("Move edge left", () => _editor.Move(PadDirection.Left, true), "⇧←");
                    Add("Move edge right", () => _editor.Move(PadDirection.Right, true), "⇧→");
                }

                if ((edges & (PadEdges.Top | PadEdges.Bottom)) != 0)
                {
                    Add("Move edge up", () => _editor.Move(PadDirection.Up, true), "⇧↑");
                    Add("Move edge down", () => _editor.Move(PadDirection.Down, true), "⇧↓");
                }

                if (_editor.CanFitEdge)
                {
                    commands.Add(FitEdgeCommand());
                }

                break;

            case OnBlockCursor:
                Add("Go into the block", () => _editor.Enter(), "Enter");
                Add("Move block left", () => _editor.Move(PadDirection.Left, true), "⇧←");
                Add("Move block right", () => _editor.Move(PadDirection.Right, true), "⇧→");
                Add("Move block up", () => _editor.Move(PadDirection.Up, true), "⇧↑");
                Add("Move block down", () => _editor.Move(PadDirection.Down, true), "⇧↓");
                if (block is GridBlock { Rows.Length: 0 })
                {
                    commands.Add(EmptyGridRowCommand());
                }

                commands.Add(RemoveBlockCommand());
                break;

            case ItemCursor:
                Add("Edit item", () => _editor.Enter(), "Enter");
                commands.Add(NewItemCommand(above: false, "Alt+;"));
                commands.Add(NewItemCommand(above: true, "Alt+⇧;"));
                commands.Add(RemoveItemCommand("Del"));
                commands.Add(MoveItemCommand(down: false, "Alt+↑"));
                commands.Add(MoveItemCommand(down: true, "Alt+↓"));
                commands.Add(LevelInCommand());
                commands.Add(LevelOutCommand());
                break;

            case GridCursor:
                Add("Edit cell", () => _editor.Enter(), "Enter");
                commands.Add(ClearCellsCommand("Del"));
                commands.Add(MoveRowCommand(down: false, "Alt+↑"));
                commands.Add(MoveRowCommand(down: true, "Alt+↓"));
                commands.Add(MoveColumnCommand(right: false, "Alt+←"));
                commands.Add(MoveColumnCommand(right: true, "Alt+→"));
                Add("Next cell", () => _editor.Tab(), "Tab");
                Add("Previous cell", () => _editor.Tab(back: true), "⇧Tab");
                break;
        }

        if (inItem)
        {
            Add("New item", () => _editor.Enter(), "Enter");
            Add("New line in item", () => _editor.NewLine(), "⇧Enter");
            Add("Level in", () => _editor.Tab(), "Tab");
            Add("Level out", () => _editor.Tab(back: true), "⇧Tab");
        }
        else if (inCell)
        {
            Add("Cell below", () => _editor.Enter(), "Enter");
            Add("New line in cell", () => _editor.NewLine(), "⇧Enter");
            Add("Next cell", () => _editor.Tab(), "Tab");
            Add("Previous cell", () => _editor.Tab(back: true), "⇧Tab");
        }
        else if (text is not null)
        {
            Add("New line in text", () => _editor.NewLine(), "⇧Enter");
            Add("Indent", () => _editor.Tab(), "Tab");
            Add("Outdent", () => _editor.Tab(back: true), "⇧Tab");
        }

        if (cursor is GridCursor || inCell)
        {
            commands.Add(ColumnWidthCommand());
            commands.Add(NewRowCommand(above: false));
            commands.Add(NewRowCommand(above: true));
            commands.Add(DuplicateRowsCommand());
            commands.Add(NewColumnCommand(left: false));
            commands.Add(NewColumnCommand(left: true));
            commands.Add(RemoveRowCommand(inCell ? string.Empty : "Alt+Del"));
            commands.Add(RemoveColumnCommand(inCell ? string.Empty : "^Del"));
            commands.Add(HeaderRowCommand());
        }

        if (cursor is TextCursor or ItemCursor or GridCursor)
        {
            commands.Add(BoldCommand());
            commands.Add(ItalicCommand());
            commands.Add(InlineCodeCommand());
            commands.Add(TextColorCommand());
            if (_editor.Cursor is TextCursor)
            {
                commands.Add(SourceCommand());
            }
        }

        if (cursor is ContentCursor)
        {
            Add("Back out", () => _editor.Esc(), "Esc");
            commands.Add(SelectAllCommand());
        }

        if (block is not null)
        {
            commands.Add(CaptionCommand());
            if (block.Width is not null || block.Height is not null)
            {
                commands.Add(FitToContentCommand());
            }
        }

        if (!string.IsNullOrEmpty(_editor.CopyText()))
        {
            commands.Add(CopyTextCommand());
            commands.Add(CopySourceCommand());
            if (cursor is not EdgeCursor)
            {
                commands.Add(CutCommand());
            }
        }

        if (cursor is CanvasCursor or GridCursor or TextCursor)
        {
            commands.Add(PasteCommand());
        }

        if (_editor.CanUndo)
        {
            commands.Add(UndoCommand());
        }

        if (_editor.CanRedo)
        {
            commands.Add(RedoCommand());
        }

        commands.Add(NewBlockCommand("New text", _editor.NewText));
        commands.Add(NewBlockCommand("New list", _editor.NewList));
        commands.Add(NewBlockCommand("New grid", _editor.NewGrid));
        if (cursor is CanvasCursor or EdgeCursor or OnBlockCursor && !_editor.Pad.Blocks.IsEmpty)
        {
            Add("Next block", () => NextBlockOrLevel(back: false), "Tab");
            Add("Previous block", () => NextBlockOrLevel(back: true), "⇧Tab");
        }

        if (FollowLinkCommand() is { } follow)
        {
            commands.Add(follow);
        }

        Add("Outline", ShowOutline, "Alt+O");
        Add("Find", OpenSearch, "^F");
        Add("Find next", () => _search.Find(next: true), "F3");
        Add("Find previous", () => _search.Find(next: false), "⇧F3");
        Add("Replace", Replace, "^R");
        commands.Add(ContextMenuCommand());
        commands.Add(new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
        commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        commands.Add(IEditorHostFilePath.Command(() => (_host as IEditorHostFilePath)?.ShowFilePathMenu()));
        commands.Add(new PaletteCommand("Close", Key.F4.WithCtrl, "^F4"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }

    // The commands that the palette and the context menu share. Each is made in one place, so that its name and key text are the
    // same in both.

    private PaletteCommand CutCommand() => new("Cut", Cut, "^X");

    private PaletteCommand CopyTextCommand() => new("Copy text", () => CopyTo(source: false), "^C");

    private PaletteCommand CopySourceCommand() => new("Copy source", () => CopyTo(source: true), "Alt+C");

    private PaletteCommand PasteCommand() => new("Paste", PasteFromClipboard, "^V");

    private PaletteCommand UndoCommand() => new("Undo", () => _editor.Undo(), "^Z");

    private PaletteCommand RedoCommand() => new("Redo", () => _editor.Redo(), "^Y");

    private PaletteCommand BoldCommand() => new("Bold", () => Format(_editor.ToggleBold), "^B");

    private PaletteCommand ItalicCommand() => new("Italic", () => Format(_editor.ToggleItalic), "^I");

    private PaletteCommand InlineCodeCommand() => new("Inline code…", () => WriteInlineCode(), "^'");

    private PaletteCommand TextColorCommand() => new("Text color…", ShowColorMenu, "Alt+B");

    private PaletteCommand SourceCommand() => new(_editor.IsSource ? "Formatted text" : "Edit source", () => _editor.ToggleSource(), "Alt+E");

    private PaletteCommand CaptionCommand() => new("Caption", EditCaption, "F2");

    private PaletteCommand FitToContentCommand() => new("Fit to content", () => _editor.FitToContent());

    private PaletteCommand FitEdgeCommand() => new("Fit edge to content", () => _editor.FitEdge(), "⇧Enter");

    private PaletteCommand RemoveBlockCommand() => new("Remove block", () => _editor.Delete(), "Del");

    private PaletteCommand NewBlockCommand(string name, Func<bool> make) => new(name, () => NewBlock(make));

    private PaletteCommand SelectAllCommand() => new("Select all", () => _editor.SelectAll(), "^A");

    private PaletteCommand ContextMenuCommand() => new("Context menu", ShowContextMenuAtCursor, "F10");

    // A row of an empty grid, which has no cell to add one from.
    private PaletteCommand EmptyGridRowCommand() => new("New row", () => _editor.Insert(), "Alt+;");

    private PaletteCommand NewRowCommand(bool above) => above
        ? new("New row above", () => _editor.Insert(above: true), "Alt+⇧;")
        : new("New row below", () => _editor.Insert(), "Alt+;");

    private PaletteCommand DuplicateRowsCommand() => new("Duplicate rows", DuplicateRows, "^D");

    // The key texts are given by the caller: inside a text, some of these keys do something else (see HandleEditing).
    private PaletteCommand NewItemCommand(bool above, string keyText) => above
        ? new("New item above", () => _editor.NewItem(above: true), keyText)
        : new("New item below", () => _editor.NewItem(above: false), keyText);

    private PaletteCommand RemoveItemCommand(string keyText) => new("Remove item", () => _editor.RemoveItem(), keyText);

    private PaletteCommand MoveItemCommand(bool down, string keyText) => down
        ? new("Move item down", () => _editor.MoveItem(down: true), keyText)
        : new("Move item up", () => _editor.MoveItem(down: false), keyText);

    private PaletteCommand LevelInCommand() => new("Level in", () => _editor.Tab(), "Tab");

    private PaletteCommand LevelOutCommand() => new("Level out", () => _editor.Tab(back: true), "⇧Tab");

    private PaletteCommand ClearCellsCommand(string keyText) => new("Clear cells", () => _editor.ClearCells(), keyText);

    private PaletteCommand MoveRowCommand(bool down, string keyText) => down
        ? new("Move row down", () => _editor.MoveRow(down: true), keyText)
        : new("Move row up", () => _editor.MoveRow(down: false), keyText);

    private PaletteCommand MoveColumnCommand(bool right, string keyText) => right
        ? new("Move column right", () => _editor.MoveColumn(right: true), keyText)
        : new("Move column left", () => _editor.MoveColumn(right: false), keyText);

    private PaletteCommand RemoveRowCommand(string keyText) => new("Remove row", () => _editor.RemoveRow(), keyText);

    private PaletteCommand RemoveColumnCommand(string keyText) => new("Remove column", () => _editor.RemoveColumn(), keyText);

    private PaletteCommand NewColumnCommand(bool left) => left
        ? new("New column left", () => _editor.InsertColumn(left: true), "^⇧;")
        : new("New column right", () => _editor.InsertColumn(), "^;");

    private PaletteCommand ColumnWidthCommand() => new("Column width…", EditColumnWidth);

    private PaletteCommand HeaderRowCommand() => new("Header row", () => _editor.ToggleHeader());

    private void NewBlock(Func<bool> make)
    {
        if (_editor.Cursor is not CanvasCursor)
        {
            ShowMessage(NotEmptyPlace, error: true);
        }
        else if (!make())
        {
            ShowMessage(TooLargeForPad, error: true);
        }
    }

    // The key for something new on the canvas: the kinds of blocks, in a menu at the cursor.
    private void ShowNewBlockMenu()
    {
        System.Drawing.Point at = _view.CursorScreenPosition;
        CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(at.X, at.Y, 1, 1),
        [
            new PaletteCommand("Text", () => NewBlock(_editor.NewText)),
            new PaletteCommand("List", () => NewBlock(_editor.NewList)),
            new PaletteCommand("Grid", () => NewBlock(_editor.NewGrid)),
        ]);
    }

    private void ShowColorMenu()
    {
        if (_editor.Cursor is not (TextCursor or ItemCursor or GridCursor))
        {
            ShowMessage(InlineFormatter.NothingToFormat, error: true);
            return;
        }

        System.Drawing.Point at = _view.CursorScreenPosition;
        CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(at.X, at.Y, 1, 1),
            AsciidocPalette.Commands(name => Format(() => _editor.SetColor(name))));
    }

    private void EditColumnWidth()
    {
        (int Block, int Column)? cell = _editor.Cursor switch
        {
            GridCursor on => (on.Block, on.Column),
            TextCursor { Place.Kind: TextPlaceKind.Cell } inside => (inside.Block, inside.Place.Column),
            _ => null,
        };
        if (cell is not { } place)
        {
            return;
        }

        var grid = (GridBlock)_editor.Pad.Blocks.First(block => block.Id == place.Block);
        AskColumnWidth(grid.ColumnWidths[place.Column]?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
    }

    private void AskColumnWidth(string initial) => TextInputDialog.Ask(Ui, this, WidthTitle, initial, typed =>
    {
        if (typed is null)
        {
            return;
        }

        string trimmed = typed.Trim();
        if (trimmed.Length == 0)
        {
            _editor.SetColumnWidth(null);
        }
        else if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int width)
            && width is >= 1 and <= PadLimits.MaxSize)
        {
            _editor.SetColumnWidth(width);
        }
        else
        {
            // Asked again once the message is dismissed, with what was typed.
            Confirm.Error(Ui, this, WidthTitle, WidthRule, () => AskColumnWidth(typed));
        }
    });

    private void ShowOutline()
    {
        IReadOnlyList<PadOutlineEntry> entries = _editor.Outline();
        if (entries.Count == 0)
        {
            ShowMessage(NoCaptions, error: true);
            return;
        }

        int? current = (_editor.Cursor as BlockBoundCursor)?.Block;
        int initial = Math.Max(0, entries.ToList().FindIndex(entry => entry.Id == current));
        DialogScope.Show(Ui, this, new OutlineDialog(Ui, entries, initial), dialog =>
        {
            if (dialog.Result is { } index)
            {
                _editor.GoTo(entries[index].Id);
                _view.Follow(wholeBlock: true);
            }
        });
    }

    /// <summary>The captions, in their order, narrowed by what is typed.</summary>
    internal sealed class OutlineDialog(IApplication app, IReadOnlyList<PadOutlineEntry> entries, int initial)
        : DocumentOutlineDialog(app, entries.Count, initial, entries.Max(entry => TextWidth.Columns(entry.Caption)),
            (filter, _) => entries.Select((entry, index) => new FilterRow(index, entry.Caption))
                .Where(row => row.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList());
}
