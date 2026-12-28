using Mdedit.Tui;
using System.Globalization;
using Mdedit.Core.Editing;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>The command palette, the menu of new blocks, the dialogs for a caption and a column width, and the outline.</summary>
internal sealed partial class PadWindow
{
    internal const string NoCaptions = "No captions";

    private const string CaptionTitle = "Caption";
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
                    Add("Fit edge to content", () => _editor.FitEdge(), "⇧Enter");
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
                    Add("New row", () => _editor.Insert(), "Alt+;");
                }

                Add("Remove block", () => _editor.Delete(), "Del");
                break;

            case ItemCursor:
                Add("Edit item", () => _editor.Enter(), "Enter");
                Add("New item below", () => _editor.Insert(), "Alt+;");
                Add("New item above", () => _editor.Insert(above: true), "Alt+⇧;");
                Add("Remove item", () => _editor.Delete(), "Del");
                Add("Move item up", () => _editor.Rearrange(PadDirection.Up), "Alt+↑");
                Add("Move item down", () => _editor.Rearrange(PadDirection.Down), "Alt+↓");
                Add("Level in", () => _editor.Tab(), "Tab");
                Add("Level out", () => _editor.Tab(back: true), "⇧Tab");
                break;

            case GridCursor:
                Add("Edit cell", () => _editor.Enter(), "Enter");
                Add("Clear cells", () => _editor.Delete(), "Del");
                Add("Move row up", () => _editor.Rearrange(PadDirection.Up), "Alt+↑");
                Add("Move row down", () => _editor.Rearrange(PadDirection.Down), "Alt+↓");
                Add("Move column left", () => _editor.Rearrange(PadDirection.Left), "Alt+←");
                Add("Move column right", () => _editor.Rearrange(PadDirection.Right), "Alt+→");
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
            Add("Column width…", EditColumnWidth);
            Add("New row below", () => _editor.Insert(), "Alt+;");
            Add("New row above", () => _editor.Insert(above: true), "Alt+⇧;");
            Add("New column right", () => _editor.InsertColumn(), "^;");
            Add("New column left", () => _editor.InsertColumn(left: true), "^⇧;");
            Add("Remove row", () => _editor.RemoveRow(), inCell ? "" : "Alt+Del");
            Add("Remove column", () => _editor.RemoveColumn(), inCell ? "" : "^Del");
            Add("Header row", () => _editor.ToggleHeader());
        }

        if (cursor is TextCursor or ItemCursor or GridCursor)
        {
            Add("Bold", () => Format(_editor.ToggleBold), "^B");
            Add("Italic", () => Format(_editor.ToggleItalic), "^I");
            Add("Text color…", ShowColorMenu, "Alt+B");
            if (_editor.Cursor is TextCursor)
                Add(_editor.IsSource ? "Formatted text" : "Edit source", () => _editor.ToggleSource(), "Alt+E");
        }

        if (cursor is ContentCursor)
        {
            Add("Back out", () => _editor.Esc(), "Esc");
            Add("Select all", () => _editor.SelectAll(), "^A");
        }

        if (block is not null)
        {
            Add("Caption…", EditCaption, "F2");
            if (block.Width is not null || block.Height is not null)
            {
                Add("Fit to content", () => _editor.FitToContent());
            }
        }

        if (!string.IsNullOrEmpty(_editor.Copy()))
        {
            Add("Copy", Copy, "^C");
            if (cursor is not EdgeCursor)
            {
                Add("Cut", Cut, "^X");
            }
        }

        if (cursor is CanvasCursor or GridCursor or TextCursor)
        {
            Add("Paste", PasteFromClipboard, "^V");
        }

        if (_editor.CanUndo)
        {
            Add("Undo", () => _editor.Undo(), "^Z");
        }

        if (_editor.CanRedo)
        {
            Add("Redo", () => _editor.Redo(), "^Y");
        }

        Add("New text", () => NewBlock(_editor.NewText));
        Add("New list", () => NewBlock(_editor.NewList));
        Add("New grid", () => NewBlock(_editor.NewGrid));
        if (cursor is CanvasCursor or EdgeCursor or OnBlockCursor && !_editor.Pad.Blocks.IsEmpty)
        {
            Add("Next block", () => NextBlockOrLevel(back: false), "Tab");
            Add("Previous block", () => NextBlockOrLevel(back: true), "⇧Tab");
        }

        Add("Outline", ShowOutline, "Alt+O");
        commands.Add(new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
        commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        commands.Add(IEditorHostFilePath.Command(() => (_host as IEditorHostFilePath)?.ShowFilePathMenu()));
        commands.Add(new PaletteCommand("Close", Key.F4.WithCtrl, "^F4"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }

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

    private void EditCaption()
    {
        if (_editor.Cursor is not BlockBoundCursor bound)
        {
            return;
        }

        string current = _editor.Pad.Blocks.First(block => block.Id == bound.Block).Caption ?? string.Empty;
        TextInputDialog.Ask(Ui, this, CaptionTitle, current, caption =>
        {
            if (caption is not null)
            {
                _editor.SetCaption(caption);
            }
        });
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
