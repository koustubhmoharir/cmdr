using Shared.Tui;
using Terminal.Gui.Input;

namespace Cfgedit.Tui;

/// <summary>
/// The key hints of the tree and of the pickers, as data: the text each shows, and the keys its labels perform when clicked (see
/// <see cref="KeyHints"/>). The texts are built from their parts, so the data and the text cannot differ.
/// </summary>
internal static class CfgeditHints
{
    // The Open file hint of both pickers: Ctrl+O opens a file through a file dialog. Declared first, as the pickers use it.
    private static Hint OpenFile { get; } = KeyHints.Bound(Key.O.WithCtrl, "^O Open file");

    // The tree's hints without the schema picker's: the left part of Tree, before the hints that the schema state adds. Declared before Tree, as the
    // static initialisers run in order.
    private static Hint TreeCore { get; } = KeyHints.Join(
        // The left text is cut at its right end on narrow terminals (see HintsLine), so the hints at the end go first. At 80 columns everything
        // up to ^O Open fits, and ^Z Undo is cut.
        KeyHints.Concat(KeyHints.Bound('a', "a"), KeyHints.Plain("/"), KeyHints.Bound('i', "i"), KeyHints.Plain(" Add")),
        KeyHints.Bound('d', "d Dup"),
        KeyHints.Bound(Key.T, "t Type"),
        KeyHints.Bound('/', "/ Find"),
        KeyHints.Bound('y', "y Copy"),
        KeyHints.Bound(Key.T.WithCtrl, "^T Text"),
        KeyHints.Bound(Key.Tab, "Tab Next"),
        KeyHints.Bound(Key.O.WithCtrl, "^O Open"),
        KeyHints.Bound(Key.Z.WithCtrl, "^Z Undo"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
        KeyHints.Bound(Key.Delete, "Del Delete"),
        KeyHints.Bound(Key.Enter, "Enter Edit"));

    // Ctrl+K opens the schema picker. It is the last hint of every tree variant, so it is the first one cut on a narrow row.
    private static Hint Schema { get; } = KeyHints.Bound(Key.K.WithCtrl, "^K Schema");

    /// <summary>
    /// The key hints of the main window, with no editor open and no schema problems or help: the tree's, then Ctrl+K. The quit key is the right part
    /// (see <see cref="Quit"/>), so it stays on the row when the left part is cut.
    /// </summary>
    public static Hint Tree { get; } = KeyHints.Join(TreeCore, Schema);

    /// <summary>
    /// The tree's hints while the document has schema problems: the tree's, then F8 (next problem), and Ctrl+K last, where it is the first cut on a
    /// narrow row.
    /// </summary>
    public static Hint TreeWithProblems { get; } = KeyHints.Join(TreeCore, KeyHints.Bound(Key.F8, "F8 Problem"), Schema);

    /// <summary>
    /// The tree's hints while a schema is Ready and can say what it knows about a place: F1 (help), then Ctrl+K last, where it is cut first on a
    /// narrow row.
    /// </summary>
    public static Hint TreeWithHelp { get; } = KeyHints.Join(TreeCore, KeyHints.Bound(Key.F1, "F1 Help"), Schema);

    /// <summary>The tree's hints with both the problems and the help: F8 (problem), then F1 (help), then Ctrl+K last.</summary>
    public static Hint TreeWithProblemsAndHelp { get; } = KeyHints.Join(TreeCore, KeyHints.Bound(Key.F8, "F8 Problem"), KeyHints.Bound(Key.F1, "F1 Help"), Schema);

    /// <summary>The key hints while the inline editor is open.</summary>
    public static Hint Editing { get; } = KeyHints.Join(
        KeyHints.Bound(Key.F4, "F4 Multi-line"),
        KeyHints.Bound(Key.Tab, "Tab Next"),
        KeyHints.Bound(Key.Esc, "Esc Cancel"),
        KeyHints.Bound(Key.Enter, "Enter Commit"));

    /// <summary>The key hints while the inline editor is open on a value that has suggestions (Ctrl+Space lists them).</summary>
    public static Hint EditingWithSuggestions { get; } = KeyHints.Join(
        KeyHints.Bound(Key.F4, "F4 Multi-line"),
        KeyHints.Bound(Key.Tab, "Tab Next"),
        KeyHints.Bound(Key.Space.WithCtrl, "^Space Suggest"),
        KeyHints.Bound(Key.Esc, "Esc Cancel"),
        KeyHints.Bound(Key.Enter, "Enter Commit"));

    /// <summary>The key hints while the text is shown (text mode). The quit key stays on the right, as in the tree.</summary>
    public static Hint TextMode { get; } = KeyHints.Join(
        KeyHints.Bound(Key.F5, "F5 Parse"),
        KeyHints.Bound(Key.T.WithCtrl, "^T Tree"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"));

    /// <summary>The key hints of the table editor, with no editor open. The quit key stays on the right, as in the tree.</summary>
    public static Hint Table { get; } = KeyHints.Join(
        KeyHints.Concat(KeyHints.Bound('a', "a"), KeyHints.Plain("/"), KeyHints.Bound('i', "i"), KeyHints.Plain(" Row")),
        KeyHints.Bound('d', "d Dup"),
        KeyHints.Bound(Key.Delete, "Del Clear"),
        KeyHints.Bound(Key.Esc, "Esc Tree"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
        KeyHints.Bound(Key.Enter, "Enter Edit"));

    /// <summary>The key hints of the table editor while its inline field or multi-line editor is open.</summary>
    public static Hint TableEditing { get; } = KeyHints.Join(
        KeyHints.Bound(Key.F4, "F4 Multi-line"),
        KeyHints.Bound(Key.Esc, "Esc Cancel"),
        KeyHints.Bound(Key.Enter, "Enter Commit"));

    /// <summary>The key hints of the table editor's inline field on a cell that has suggestions (Ctrl+Space lists them).</summary>
    public static Hint TableEditingWithSuggestions { get; } = KeyHints.Join(
        KeyHints.Bound(Key.F4, "F4 Multi-line"),
        KeyHints.Bound(Key.Space.WithCtrl, "^Space Suggest"),
        KeyHints.Bound(Key.Esc, "Esc Cancel"),
        KeyHints.Bound(Key.Enter, "Enter Commit"));

    /// <summary>The quit key, shown at the right edge of the main window's hints.</summary>
    public static Hint Quit { get; } = KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit");

    /// <summary>The key hints of the picker at startup. Esc and Ctrl+Q quit.</summary>
    public static Hint Picker { get; } = KeyHints.Join(
        KeyHints.Plain("0-9 Select by number"),
        OpenFile,
        KeyHints.Bound(Key.Delete, "Del Remove"),
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Concat(KeyHints.Bound(Key.Esc, "Esc"), KeyHints.Plain("/"), KeyHints.Bound(Key.Q.WithCtrl, "^Q"), KeyHints.Plain(" Quit")));

    /// <summary>The key hints of the picker shown over the main window. Esc goes back to the document, and Ctrl+Q quits.</summary>
    public static Hint OpenPicker { get; } = KeyHints.Join(
        KeyHints.Plain("0-9 Select by number"),
        OpenFile,
        KeyHints.Bound(Key.Delete, "Del Remove"),
        KeyHints.Bound(Key.Esc, "Esc back"),
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Q.WithCtrl, "^Q quit"));
}
