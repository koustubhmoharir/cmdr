using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>
/// The key hints of the grid and of the picker, as data: the text each shows, and the keys its labels perform when clicked (see
/// <see cref="KeyHints"/>), and the commands of the palette (see <see cref="GridCommands"/>).
/// </summary>
internal static class CsveditHints
{
    // The Open file hint of both pickers: Ctrl+O opens a file through a file dialog. Declared first, as the pickers use it.
    private static Hint OpenFile { get; } = KeyHints.Bound(Key.O.WithCtrl, "^O Open");

    /// <summary>
    /// The key hints of the grid, the most important first, so that the row keeps them when it is cut: the cursor moves, the freeze, and Open.
    /// The palette's key and Quit are the right part (see <see cref="Right"/>), so they stay on the row when the left part is cut.
    /// </summary>
    public static Hint Grid { get; } = KeyHints.Join(
        KeyHints.Plain("↑↓←→ Move"),
        KeyHints.Bound(MainWindow.FormulaAreaKey, "Alt+F Formulas"),
        KeyHints.Bound(MainWindow.FreezeKey, "Alt+Z Freeze"),
        OpenFile,
        KeyHints.Bound(MainWindow.LayoutKey, "Alt+L Layout"),
        KeyHints.Bound(MainWindow.EditKey, "F2 Edit"),
        KeyHints.Bound(MainWindow.ClearKey, "Del Clear"),
        KeyHints.Bound(MainWindow.UndoKey, "^Z Undo"),
        KeyHints.Bound(MainWindow.SaveKey, "^S Save"));

    /// <summary>The key hints while the search bar is open: the count, the moves between matches, the Replace dialog, and Esc, which cancels a search and then closes the bar.</summary>
    public static Hint Searching { get; } = KeyHints.Join(
        KeyHints.Bound(MainWindow.CountKey, "Alt+N Count"),
        KeyHints.Bound(MainWindow.FindNextKey, "F3 Next"),
        KeyHints.Bound(MainWindow.FindPreviousKey, "⇧F3 Previous"),
        KeyHints.Bound(MainWindow.ReplaceKey, "^R Replace"),
        KeyHints.Bound(Key.Esc, "Esc Close"));

    /// <summary>The quit key, shown at the right edge of the grid's hints.</summary>
    public static Hint Quit { get; } = KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit");

    /// <summary>The right part of the window's hints: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, Quit);

    /// <summary>The key hints of the picker at startup. Esc and Ctrl+Q quit.</summary>
    public static Hint Picker { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFile,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Concat(KeyHints.Bound(Key.Esc, "Esc"), KeyHints.Plain("/"), KeyHints.Bound(Key.Q.WithCtrl, "^Q"), KeyHints.Plain(" Quit")));

    /// <summary>The key hints of the picker shown over the grid. Esc goes back to the document, and Ctrl+Q quits.</summary>
    public static Hint OpenPicker { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFile,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Bound(Key.Esc, "Esc Back"),
        KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>Commands shared by the palette and the column header menu.</summary>
    public static IReadOnlyList<PaletteCommand> ColumnCommands(bool pinned) =>
    [
        new("Insert column left", MainWindow.InsertLeftKey, "^⇧I"),
        new("Insert column right", MainWindow.InsertRightKey, "^I"),
        new("Delete columns", MainWindow.DeleteColumnsKey, "Alt+Del"),
        new("Set column type", MainWindow.SetColumnTypeKey, string.Empty),
        new("Formula area", MainWindow.FormulaAreaKey, "Alt+F"),
        new(pinned ? "Unfreeze separator" : "Freeze separator", MainWindow.FreezeSeparatorKey, "Alt+⇧F"),
        new("Fill down", MainWindow.FillDownKey, "^Enter"),
    ];

    internal static IReadOnlyList<PaletteCommand> RowCommands { get; } =
    [
        new("Insert row below", MainWindow.InsertKey, "Ins"),
        new("Insert row above", MainWindow.InsertAboveKey, "Alt+Ins"),
        new("Duplicate rows", MainWindow.DuplicateKey, "^D"),
        new("Delete rows", MainWindow.DeleteRowsKey, "^Del"),
        new("Move rows up", MainWindow.MoveUpKey, "Alt+↑"),
        new("Move rows down", MainWindow.MoveDownKey, "Alt+↓"),
    ];

    /// <summary>
    /// The commands of the palette, in the order they are listed: the grid's keys, the column commands after the row commands, then the file and
    /// the quit. Edit skipped lines is listed when <paramref name="skippedLines"/> is set (the layout skips lines); it has no key of its own.
    /// </summary>
    /// <param name="skippedLines">Whether the layout skips lines.</param>
    /// <param name="pinned">Whether the formula separator is currently pinned.</param>
    public static IReadOnlyList<PaletteCommand> GridCommands(bool skippedLines = false, bool pinned = false)
    {
        List<PaletteCommand> commands =
        [
            new("Next cell", Key.Tab, "Tab"),
            new("Previous cell", Key.Tab.WithShift, "⇧Tab"),
            new("Go to row", MainWindow.GoToKey, "^G"),
            new("Find", MainWindow.FindKey, "^F"),
            new("Find next", MainWindow.FindNextKey, "F3"),
            new("Find previous", MainWindow.FindPreviousKey, "⇧F3"),
            new("Count matching rows", MainWindow.CountKey, "Alt+N"),
            new("Replace", MainWindow.ReplaceKey, "^R"),
            new("Copy", MainWindow.CopyKey, "^C"),
            new("Copy as CSV", MainWindow.CopyCsvKey, "Alt+C"),
            new("Select all", MainWindow.SelectAllKey, "^A"),
            new("Edit cell", MainWindow.EditKey, "F2"),
            new("Edit in a multi-line editor", MainWindow.MultilineKey, "⇧F2"),
            new("Rename column", MainWindow.RenameKey, "^F2"),
            new("Clear cells", MainWindow.ClearKey, "Del"),
            .. RowCommands,
            .. ColumnCommands(pinned),
            new("Move separator left", MainWindow.SeparatorLeftKey, "Alt+⇧←"),
            new("Move separator right", MainWindow.SeparatorRightKey, "Alt+⇧→"),
            new("Recalculate formulas", MainWindow.RecalculateKey, "F9"),
            new("Cut", MainWindow.CutKey, "^X"),
            new("Paste", MainWindow.PasteKey, "^V"),
            new("Undo", MainWindow.UndoKey, "^Z"),
            new("Redo", MainWindow.RedoKey, "^Y"),
            new("Show value", MainWindow.ShowValuePaletteKey, string.Empty),
            new("Scroll up", MainWindow.ScrollUpKey, "^↑"),
            new("Scroll down", MainWindow.ScrollDownKey, "^↓"),
            new("Freeze columns", MainWindow.FreezeKey, "Alt+Z"),
            new("Select column", MainWindow.SelectColumnKey, "^Space"),
            new("Save", MainWindow.SaveKey, "^S"),
            new("Open file", Key.O.WithCtrl, "^O"),
            new("Layout", MainWindow.LayoutKey, "Alt+L"),
        ];
        if (skippedLines)
        {
            commands.Add(new PaletteCommand("Edit skipped lines", MainWindow.EditSkippedKey, string.Empty));
        }

        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }
}
