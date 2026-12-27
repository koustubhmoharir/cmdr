using Mdedit.Core;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Mdedit.Tui;

/// <summary>
/// The key hints of the viewer, as data: the text each shows, and the keys its labels perform when clicked (see
/// <see cref="KeyHints"/>).
/// </summary>
internal static class MdeditHints
{
    /// <summary>
    /// The key hints of the viewer, the most important first, so that the row keeps them when it is cut: Source, Read, Save, Find, Copy, Fold,
    /// Outline, Browse, Go to line, Lines. The quit key is the right part (see <see cref="Quit"/>), so it stays on the row when the left part is cut.
    /// </summary>
    public static Hint View { get; } = KeyHints.Join(
        KeyHints.Bound(MainWindow.ModeKey, "Alt+E Source"),
        KeyHints.Bound(MainWindow.ReadKey, "Alt+R Read"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
        KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
        KeyHints.Bound(Key.C.WithCtrl, "^C Copy"),
        KeyHints.Bound(RenderedView.ToggleFoldKey, "Alt+Z Fold"),
        KeyHints.Bound(MainWindow.OutlineKey, "Alt+O Outline"),
        KeyHints.Bound(Key.O.WithCtrl, "^O Browse"),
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
    /// The key hints of edit mode for a syntax that can edit its view: the view, read mode, the save, the find, the word wrap, the fold, the
    /// outline, go to line and the line numbers, then the file path (the rarest, so it is cut first), then the quit key at the right.
    /// </summary>
    public static Hint Edit { get; } = EditRow(readMode: true);

    /// <summary>
    /// The key hints of edit mode for a syntax that cannot edit its view: the same row without read mode, as there Alt+R would do what Alt+E does
    /// (see <see cref="ReadKeys.For"/>).
    /// </summary>
    public static Hint EditWithoutRead { get; } = EditRow(readMode: false);

    /// <summary>The key hints of edit mode for a syntax: read mode is in the row only where the view can be edited, as in the palette.</summary>
    /// <param name="syntax">The syntax of the document.</param>
    public static Hint EditFor(IDocumentSyntax syntax) => syntax.CanEditView ? Edit : EditWithoutRead;

    private static Hint EditRow(bool readMode)
    {
        var parts = new List<Hint> { KeyHints.Bound(MainWindow.ModeKey, "Alt+E View") };
        if (readMode)
        {
            parts.Add(KeyHints.Bound(MainWindow.ReadKey, "Alt+R Read"));
        }

        parts.AddRange(
        [
            KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
            KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
            KeyHints.Bound(SourceEditor.WrapKey, "Alt+W Wrap"),
            KeyHints.Bound(SourceEditor.FoldKey, "Alt+Z Fold"),
            KeyHints.Bound(MainWindow.OutlineKey, "Alt+O Outline"),
            KeyHints.Bound(MainWindow.GoToLineKey, "^G Go to line"),
            KeyHints.Bound(MainWindow.LineNumbersKey, "Alt+L Lines"),
            KeyHints.Bound(MainWindow.FilePathKey, "⇧F1 Path"),
        ]);
        return KeyHints.Join([.. parts]);
    }

    /// <summary>The quit key, shown at the right edge of the viewer's hints.</summary>
    public static Hint Quit { get; } = KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit");

    /// <summary>The right part of the window's hints in both modes: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, Quit);

    /// <summary>
    /// The commands of the palette in view mode, in the order they are listed. In a table cell, Next and Previous cell (Tab and Shift+Tab) take
    /// the place of Next and Previous link, and the table commands are listed; Back and Forward are listed only outside a table cell, where
    /// Alt+Left and Alt+Right go back and forward. Follow link is listed on a link.
    /// </summary>
    /// <param name="onLink">Whether the caret is on a link.</param>
    /// <param name="inTable">Whether the caret is in a table cell.</param>
    /// <param name="syntax">The syntax of the document. Null is Markdown.</param>
    public static IReadOnlyList<PaletteCommand> ViewCommands(bool onLink, bool inTable, IDocumentSyntax? syntax = null)
    {
        var commands = new List<PaletteCommand>
        {
            new("Edit source", MainWindow.ModeKey, "Alt+E"),
            new("Read mode", MainWindow.ReadKey, "Alt+R"),
            new("Replace", Key.R.WithCtrl, "^R"),
            new("Save", Key.S.WithCtrl, "^S"),
            new("Find", Key.F.WithCtrl, "^F"),
            new("Find next", Key.F3, "F3"),
            new("Find previous", Key.F3.WithShift, "⇧F3"),
            new("Copy text", Key.C.WithCtrl, "^C"),
            new(DocumentLanguage.CopySourceName(syntax ?? MarkdownSyntax.Instance), Key.C.WithAlt, "Alt+C"),
            new("Cut", Key.X.WithCtrl, "^X"),
            new("Paste", Key.V.WithCtrl, "^V"),
            new("Bold", MainWindow.BoldKey, "^B"),
            new("Italic", MainWindow.ItalicKey, "^I"),
            new("Inline code…", MainWindow.InlineCodeKey, "^'"),
            new("Delete word before", Key.Backspace.WithCtrl, "^⌫"),
            new("Delete word after", Key.Delete.WithCtrl, "^Del"),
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
            commands.Add(new PaletteCommand("Back", Key.CursorLeft.WithAlt, "Alt+←"));
            commands.Add(new PaletteCommand("Forward", Key.CursorRight.WithAlt, "Alt+→"));
        }

        commands.Add(new PaletteCommand("Context menu", Key.F10.WithShift, "⇧F10"));
        commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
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
    /// <param name="syntax">The syntax of the document. Null is Markdown.</param>
    public static IReadOnlyList<PaletteCommand> ReadCommands(bool onLink, bool inTable, IDocumentSyntax? syntax = null)
    {
        syntax ??= MarkdownSyntax.Instance;
        var commands = new List<PaletteCommand>();
        foreach (ReadKey entry in ReadKeys.For(syntax).Where(entry => Applies(entry.When, onLink, inTable)))
        {
            commands.Add(new PaletteCommand(entry.Name, entry.Bare, entry.KeyText));
        }

        // Without an editable view the bare e is the entry for the source (see ReadKeys.For).
        if (syntax.CanEditView)
        {
            commands.Add(new PaletteCommand("Edit source", MainWindow.ModeKey, "Alt+E"));
        }

        commands.Add(new PaletteCommand("Replace", Key.R.WithCtrl, "^R"));
        commands.Add(new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
        commands.Add(new PaletteCommand("Line numbers", MainWindow.LineNumbersKey, "Alt+L"));
        commands.Add(new PaletteCommand("Context menu", Key.F10.WithShift, "⇧F10"));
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

        commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }

    // Whether a read-mode key is listed for the caret's place.
    private static bool Applies(ReadWhen when, bool onLink, bool inTable) => when switch
    {
        ReadWhen.Link => onLink,
        ReadWhen.Table => inTable,
        _ => true,
    };

    /// <summary>
    /// The commands of the palette in edit mode, in the order they are listed. Undo and Redo are the editor's own keys (Ctrl+Z and Ctrl+Y, bound
    /// by the text area), so the palette raises them into the editor. When the syntax cannot edit the view, View and Read mode would both go to
    /// read mode, so only View is listed.
    /// </summary>
    /// <param name="syntax">The syntax of the document. Null is Markdown.</param>
    public static IReadOnlyList<PaletteCommand> EditCommands(IDocumentSyntax? syntax = null) =>
    [
        new("View", MainWindow.ModeKey, "Alt+E"),
        .. (syntax ?? MarkdownSyntax.Instance).CanEditView ? [new PaletteCommand("Read mode", MainWindow.ReadKey, "Alt+R")] : Array.Empty<PaletteCommand>(),
        new("Replace", Key.R.WithCtrl, "^R"),
        new("Save", Key.S.WithCtrl, "^S"),
        new("Find", Key.F.WithCtrl, "^F"),
        new("Find next", Key.F3, "F3"),
        new("Find previous", Key.F3.WithShift, "⇧F3"),
        new("Undo", Key.Z.WithCtrl, "^Z"),
        new("Redo", Key.Y.WithCtrl, "^Y"),
        new("Bold", MainWindow.BoldKey, "^B"),
        new("Italic", MainWindow.ItalicKey, "^I"),
        new("Inline code…", MainWindow.InlineCodeKey, "^'"),
        new("Word wrap", SourceEditor.WrapKey, "Alt+W"),
        new("Toggle fold", SourceEditor.FoldKey, "Alt+Z"),
        new("Toggle all folds", RenderedView.ToggleAllFoldsKey, "Alt+0"),
        new("Outline", MainWindow.OutlineKey, "Alt+O"),
        new("Go to line", MainWindow.GoToLineKey, "^G"),
        new("Line numbers", MainWindow.LineNumbersKey, "Alt+L"),
        new("Browse files", Key.O.WithCtrl, "^O"),
        new("File path", MainWindow.FilePathKey, "⇧F1"),
        new("Quit", Key.Q.WithCtrl, "^Q"),
    ];
}
