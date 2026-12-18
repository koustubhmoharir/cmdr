using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex;

/// <summary>
/// The key hints of the text editor, as data: the text each shows, the keys its labels perform when clicked (see <see cref="KeyHints"/>), and
/// the commands of its palette. Ctrl+H, the alias of Replace, has no hint and no palette command: many terminals send it as Backspace.
/// </summary>
internal static class TextEditorHints
{
    /// <summary>
    /// The key hints of the text, the most important first, so that the row keeps them when it is cut: the search and the replace, the go to line,
    /// the undo and redo, Save, and the line numbers. The palette's key and Quit are the right part (see <see cref="Right"/>).
    /// </summary>
    public static Hint Edit { get; } = KeyHints.Join(
        KeyHints.Bound(TextEditorView.FindKey, "^F Find"),
        KeyHints.Bound(TextEditorView.FindNextKey, "F3 Next"),
        KeyHints.Bound(TextEditorView.FindPreviousKey, "⇧F3 Previous"),
        KeyHints.Bound(TextEditorView.ReplaceKey, "^R Replace"),
        KeyHints.Bound(TextEditorView.GoToLineKey, "^G Go to line"),
        KeyHints.Bound(TextEditorView.UndoKey, "^Z Undo"),
        KeyHints.Bound(TextEditorView.RedoKey, "^Y Redo"),
        KeyHints.Bound(TextEditorView.SaveKey, "^S Save"),
        KeyHints.Bound(TextEditorView.LineNumbersKey, "Alt+L Lines"));

    /// <summary>The right part of the hints, at the right edge: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(TextEditorView.QuitKey, "^Q Quit"));

    /// <summary>
    /// The commands of the palette: the keys of the hints, then File path (Shift+F1, which the workspace shows for a hosted editor), then Quit.
    /// </summary>
    public static IReadOnlyList<PaletteCommand> Commands { get; } =
    [
        new("Find", TextEditorView.FindKey, "^F"),
        new("Find next", TextEditorView.FindNextKey, "F3"),
        new("Find previous", TextEditorView.FindPreviousKey, "⇧F3"),
        new("Replace", TextEditorView.ReplaceKey, "^R"),
        new("Go to line", TextEditorView.GoToLineKey, "^G"),
        new("Line numbers", TextEditorView.LineNumbersKey, "Alt+L"),
        new("Undo", TextEditorView.UndoKey, "^Z"),
        new("Redo", TextEditorView.RedoKey, "^Y"),
        new("Save", TextEditorView.SaveKey, "^S"),
        new("File path", TextEditorView.FilePathKey, "⇧F1"),
        new("Quit", TextEditorView.QuitKey, "^Q"),
    ];
}
