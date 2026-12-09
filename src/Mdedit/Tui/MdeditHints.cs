using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Mdedit.Tui;

/// <summary>
/// The key hints of the viewer and of the pickers, as data: the text each shows, and the keys its labels perform when clicked (see
/// <see cref="KeyHints"/>).
/// </summary>
internal static class MdeditHints
{
    // The Open file hint of both pickers: Ctrl+O opens a file through a file dialog. Declared first, as the pickers use it.
    private static Hint OpenFile { get; } = KeyHints.Bound(Key.O.WithCtrl, "^O Open");

    /// <summary>
    /// The key hints of the viewer, the most important first, so that the row keeps them when it is cut: Source, Save, Find, Copy, Fold,
    /// Outline, Open, Go to line, Lines. The quit key is the right part (see <see cref="Quit"/>), so it stays on the row when the left part is cut.
    /// </summary>
    public static Hint View { get; } = KeyHints.Join(
        KeyHints.Bound(MainWindow.ModeKey, "^E Source"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
        KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
        KeyHints.Bound(Key.C.WithCtrl, "^C Copy"),
        KeyHints.Bound(RenderedView.ToggleFoldKey, "Alt+Z Fold"),
        KeyHints.Bound(MainWindow.OutlineKey, "Alt+O Outline"),
        KeyHints.Bound(Key.O.WithCtrl, "^O Open"),
        KeyHints.Bound(MainWindow.GoToLineKey, "^G Go to line"),
        KeyHints.Bound(MainWindow.LineNumbersKey, "Alt+L Lines"),
        KeyHints.Bound(MainWindow.FilePathKey, "⇧F1 Path"));

    /// <summary>
    /// The key hints of read mode: the bare keys that have a hint (see <see cref="ReadKey.Hint"/>), most important first, then the line numbers and
    /// the file path. The keys are bound to the bare keys, so a click on a label runs the key as a typed key does.
    /// </summary>
    public static Hint Read { get; } = KeyHints.Join(
        [
            .. ReadKeys.All.Where(entry => entry.Hint is not null).Select(entry => KeyHints.Bound(entry.Bare, $"{entry.KeyText} {entry.Hint}")),
            KeyHints.Bound(MainWindow.LineNumbersKey, "Alt+L Lines"),
            KeyHints.Bound(MainWindow.FilePathKey, "⇧F1 Path"),
        ]);

    /// <summary>
    /// The key hints of edit mode: the view, the save, the find, the word wrap, the fold, the outline, go to line and the line numbers, then the
    /// file path (the rarest, so it is cut first), then the quit key at the right.
    /// </summary>
    public static Hint Edit { get; } = KeyHints.Join(
        KeyHints.Bound(MainWindow.ModeKey, "^E View"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
        KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
        KeyHints.Bound(SourceEditor.WrapKey, "Alt+W Wrap"),
        KeyHints.Bound(SourceEditor.FoldKey, "Alt+Z Fold"),
        KeyHints.Bound(MainWindow.OutlineKey, "Alt+O Outline"),
        KeyHints.Bound(MainWindow.GoToLineKey, "^G Go to line"),
        KeyHints.Bound(MainWindow.LineNumbersKey, "Alt+L Lines"),
        KeyHints.Bound(MainWindow.FilePathKey, "⇧F1 Path"));

    /// <summary>The quit key, shown at the right edge of the viewer's hints.</summary>
    public static Hint Quit { get; } = KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit");

    /// <summary>The right part of the window's hints in both modes: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, Quit);

    /// <summary>The key hints of the picker at startup. Esc and Ctrl+Q quit.</summary>
    public static Hint Picker { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFile,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Concat(KeyHints.Bound(Key.Esc, "Esc"), KeyHints.Plain("/"), KeyHints.Bound(Key.Q.WithCtrl, "^Q"), KeyHints.Plain(" Quit")));

    /// <summary>The key hints of the picker shown over the viewer. Esc goes back to the document, and Ctrl+Q quits.</summary>
    public static Hint OpenPicker { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFile,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Bound(Key.Esc, "Esc Back"),
        KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>
    /// The commands of the palette in view mode, in the order they are listed. In a table cell, Next and Previous cell (Tab and Shift+Tab) take
    /// the place of Next and Previous link, and the table commands are listed; Back and Forward are listed only outside a table cell, where
    /// Alt+Left and Alt+Right go back and forward. Follow link is listed on a link.
    /// </summary>
    /// <param name="onLink">Whether the caret is on a link.</param>
    /// <param name="inTable">Whether the caret is in a table cell.</param>
    /// <param name="canGoBack">Whether the back stack has a file to go back to.</param>
    /// <param name="canGoForward">Whether the forward list has a file to go forward to.</param>
    public static IReadOnlyList<PaletteCommand> ViewCommands(bool onLink, bool inTable, bool canGoBack, bool canGoForward = false)
    {
        var commands = new List<PaletteCommand>
        {
            new("Edit source", MainWindow.ModeKey, "^E"),
            new("Read mode", MainWindow.ReadKey, "^R"),
            new("Save", Key.S.WithCtrl, "^S"),
            new("Find", Key.F.WithCtrl, "^F"),
            new("Find next", Key.F3, "F3"),
            new("Find previous", Key.F3.WithShift, "⇧F3"),
            new("Copy text", Key.C.WithCtrl, "^C"),
            new("Copy Markdown", Key.C.WithAlt, "Alt+C"),
            new("Cut", Key.X.WithCtrl, "^X"),
            new("Paste", Key.V.WithCtrl, "^V"),
            new("Undo", Key.Z.WithCtrl, "^Z"),
            new("Redo", Key.Y.WithCtrl, "^Y"),
            new("Toggle fold", RenderedView.ToggleFoldKey, "Alt+Z"),
            new("Toggle all folds", RenderedView.ToggleAllFoldsKey, "Alt+0"),
        };

        for (int level = 1; level <= RenderedView.LevelKeys.Length; level++)
        {
            commands.Add(new PaletteCommand($"Show headings to level {level}", RenderedView.LevelKeys[level - 1], $"Alt+{level}"));
        }

        commands.Add(new PaletteCommand("Outline", MainWindow.OutlineKey, "Alt+O"));
        commands.Add(new PaletteCommand("Go to line", MainWindow.GoToLineKey, "^G"));
        commands.Add(new PaletteCommand("Line numbers", MainWindow.LineNumbersKey, "Alt+L"));

        if (inTable)
        {
            commands.Add(new PaletteCommand("Edit cell", Key.F2, "F2"));
            commands.Add(new PaletteCommand("Next cell", Key.Tab, "Tab"));
            commands.Add(new PaletteCommand("Previous cell", Key.Tab.WithShift, "⇧Tab"));
        }
        else
        {
            commands.Add(new PaletteCommand("Next link", Key.Tab, "Tab"));
            commands.Add(new PaletteCommand("Previous link", Key.Tab.WithShift, "⇧Tab"));
        }

        if (onLink)
        {
            commands.Add(new PaletteCommand("Follow link", Key.Enter.WithCtrl, "^Enter"));
        }

        if (inTable)
        {
            commands.Add(new PaletteCommand("Table menu", MainWindow.TableMenuKey, "Alt+T"));
            commands.Add(new PaletteCommand("Move row up", Key.CursorUp.WithAlt, "Alt+↑"));
            commands.Add(new PaletteCommand("Move row down", Key.CursorDown.WithAlt, "Alt+↓"));
            commands.Add(new PaletteCommand("Move column left", Key.CursorLeft.WithAlt, "Alt+←"));
            commands.Add(new PaletteCommand("Move column right", Key.CursorRight.WithAlt, "Alt+→"));
        }
        else
        {
            if (canGoBack)
            {
                commands.Add(new PaletteCommand("Back", Key.CursorLeft.WithAlt, "Alt+←"));
            }

            if (canGoForward)
            {
                commands.Add(new PaletteCommand("Forward", Key.CursorRight.WithAlt, "Alt+→"));
            }
        }

        commands.Add(new PaletteCommand("Context menu", PopoverMenu.DefaultKey, "⇧F10"));
        commands.Add(new PaletteCommand("Open file", Key.O.WithCtrl, "^O"));
        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }

    /// <summary>
    /// The commands of the palette in read mode: the read-mode keys of <see cref="ReadKeys"/> that apply here, with the bare key as their label, then
    /// the commands that keep their modifier keys. Read mode has no editing commands and no Read mode entry (the mode is already in).
    /// </summary>
    /// <param name="onLink">Whether the caret is on a link.</param>
    /// <param name="inTable">Whether the caret is in a table cell.</param>
    /// <param name="canGoBack">Whether the back stack has a file to go back to.</param>
    /// <param name="canGoForward">Whether the forward list has a file to go forward to.</param>
    public static IReadOnlyList<PaletteCommand> ReadCommands(bool onLink, bool inTable, bool canGoBack, bool canGoForward)
    {
        var commands = new List<PaletteCommand>();
        foreach (ReadKey entry in ReadKeys.All.Where(entry => Applies(entry.When, onLink, inTable, canGoBack, canGoForward)))
        {
            commands.Add(new PaletteCommand(entry.Name, entry.Bare, entry.KeyText));
        }

        commands.Add(new PaletteCommand("Edit source", MainWindow.ModeKey, "^E"));
        commands.Add(new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
        commands.Add(new PaletteCommand("Line numbers", MainWindow.LineNumbersKey, "Alt+L"));
        commands.Add(new PaletteCommand("Context menu", PopoverMenu.DefaultKey, "⇧F10"));
        if (inTable)
        {
            commands.Add(new PaletteCommand("Next cell", Key.Tab, "Tab"));
            commands.Add(new PaletteCommand("Previous cell", Key.Tab.WithShift, "⇧Tab"));
        }
        else
        {
            commands.Add(new PaletteCommand("Next link", Key.Tab, "Tab"));
            commands.Add(new PaletteCommand("Previous link", Key.Tab.WithShift, "⇧Tab"));
        }

        commands.Add(new PaletteCommand("Open file", Key.O.WithCtrl, "^O"));
        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }

    // Whether a read-mode key is listed for the caret's place and the back and forward lists.
    private static bool Applies(ReadWhen when, bool onLink, bool inTable, bool canGoBack, bool canGoForward) => when switch
    {
        ReadWhen.Link => onLink,
        ReadWhen.Table => inTable,
        ReadWhen.Back => canGoBack,
        ReadWhen.Forward => canGoForward,
        _ => true,
    };

    /// <summary>
    /// The commands of the palette in edit mode, in the order they are listed. Undo and Redo are the editor's own keys (Ctrl+Z and Ctrl+Y, bound
    /// by the text area), so the palette raises them into the editor.
    /// </summary>
    public static IReadOnlyList<PaletteCommand> EditCommands() =>
    [
        new("View", MainWindow.ModeKey, "^E"),
        new("Read mode", MainWindow.ReadKey, "^R"),
        new("Save", Key.S.WithCtrl, "^S"),
        new("Find", Key.F.WithCtrl, "^F"),
        new("Find next", Key.F3, "F3"),
        new("Find previous", Key.F3.WithShift, "⇧F3"),
        new("Undo", Key.Z.WithCtrl, "^Z"),
        new("Redo", Key.Y.WithCtrl, "^Y"),
        new("Word wrap", SourceEditor.WrapKey, "Alt+W"),
        new("Toggle fold", SourceEditor.FoldKey, "Alt+Z"),
        new("Toggle all folds", RenderedView.ToggleAllFoldsKey, "Alt+0"),
        new("Outline", MainWindow.OutlineKey, "Alt+O"),
        new("Go to line", MainWindow.GoToLineKey, "^G"),
        new("Line numbers", MainWindow.LineNumbersKey, "Alt+L"),
        new("Open file", Key.O.WithCtrl, "^O"),
        new("File path", MainWindow.FilePathKey, "⇧F1"),
        new("Quit", Key.Q.WithCtrl, "^Q"),
    ];
}
