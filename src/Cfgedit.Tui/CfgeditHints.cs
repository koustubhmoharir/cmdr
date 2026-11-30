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
    private static Hint OpenFile { get; } = KeyHints.Bound(Key.O.WithCtrl, "^O Open");

    // The tree's hints: the left part of every tree variant, before the hints that the schema state adds. The standalone editor has Ctrl+O (open
    // another file); a hosted editor does not (see the hosting notes in docs/hosted-cfgedit-design.md, section 4), so the hosted list has no ^O.
    // T Table is shown only when the cursor's node can be shown as a table. Declared before the variants, as the static initialisers run in order.
    private static Hint TreeCoreFor(bool hosted, bool table)
    {
        // The left text is cut at its right end on narrow terminals (see HintsLine), so the hints at the end go first. At 80 columns everything
        // up to ^O Open fits, and ^Z Undo is cut.
        var hints = new List<Hint>
        {
            KeyHints.Concat(KeyHints.Bound('a', "a"), KeyHints.Plain("/"), KeyHints.Bound('i', "i"), KeyHints.Plain(" Add")),
            KeyHints.Bound('d', "d Dup"),
            KeyHints.Bound(Key.T, "t Type"),
        };
        if (table)
        {
            hints.Add(KeyHints.Bound('T', "T Table"));
        }

        hints.Add(KeyHints.Bound('/', "/ Find"));
        hints.Add(KeyHints.Bound('c', "c Copy"));
        hints.Add(KeyHints.Bound(Key.E.WithCtrl, "^E Text"));
        hints.Add(KeyHints.Bound(Key.Tab, "Tab Next"));
        if (!hosted)
        {
            hints.Add(KeyHints.Bound(Key.O.WithCtrl, "^O Open"));
        }

        hints.Add(KeyHints.Bound(Key.Z.WithCtrl, "^Z Undo"));
        hints.Add(KeyHints.Bound(Key.S.WithCtrl, "^S Save"));
        hints.Add(KeyHints.Bound(Key.Delete, "Del Delete"));
        hints.Add(KeyHints.Bound(Key.Enter, "Enter Edit"));
        return KeyHints.Join([.. hints]);
    }

    // Ctrl+K opens the schema picker. It is the last hint of every tree variant, so it is the first one cut on a narrow row.
    private static Hint Schema { get; } = KeyHints.Bound(Key.K.WithCtrl, "^K Schema");

    // Shift+F1 shows the file's path (the File path dialog). It is the rarest key of the row, so it is declared with the schema hint and is the last
    // hint of every tree variant: a narrow row cuts it first, before Ctrl+K and the problem and help hints.
    private static Hint FilePath { get; } = KeyHints.Bound(MainWindow.FilePathKey, "⇧F1 Path");

    // One tree variant: the core, then the problem and help hints that apply, then Ctrl+K, then Shift+F1 last. A hosted editor has no picker, so no Ctrl+K.
    private static Hint TreeWith(bool hosted, bool problems, bool help, bool table)
    {
        var hints = new List<Hint> { TreeCoreFor(hosted, table) };
        if (problems)
        {
            hints.Add(KeyHints.Bound(Key.F8, "F8 Problem"));
        }

        if (help)
        {
            hints.Add(KeyHints.Bound(Key.F1, "F1 Help"));
        }

        if (!hosted)
        {
            hints.Add(Schema);
        }

        hints.Add(FilePath);
        return KeyHints.Join([.. hints]);
    }

    /// <summary>
    /// The key hints of the main window, with no editor open: the tree's, with F8 (next problem) when the document has schema problems, F1 (help)
    /// when the schema can say what it knows about the place, and Ctrl+K last. The quit key is the right part (see <see cref="Quit"/>), so it stays
    /// on the row when the left part is cut.
    /// </summary>
    /// <param name="problems">The document has schema problems: F8 is shown.</param>
    /// <param name="help">The schema can say what it knows about the place: F1 is shown.</param>
    /// <param name="table">The cursor's node can be shown as a table: T Table is shown.</param>
    public static Hint Tree(bool problems, bool help, bool table) => TreeWith(hosted: false, problems, help, table);

    /// <summary>
    /// The hosted tree's hints for the given problems and help: as the standalone tree's, with no Ctrl+O and no Ctrl+K (the file is the host's, and its
    /// schema is forced).
    /// </summary>
    /// <param name="problems">The document has schema problems: F8 is shown.</param>
    /// <param name="help">The schema can say what it knows about the place: F1 is shown.</param>
    /// <param name="table">The cursor's node can be shown as a table: T Table is shown.</param>
    public static Hint Hosted(bool problems, bool help, bool table) => TreeWith(hosted: true, problems, help, table);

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
        KeyHints.Bound(Key.E.WithCtrl, "^E Tree"),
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

    /// <summary>The quit key of a hosted editor: it leaves the editor for the host, which is named (Ctrl+Q does the same as Quit).</summary>
    /// <param name="host">The host's name, as the title shows it.</param>
    public static Hint HostedQuit(string host) => KeyHints.Bound(Key.Q.WithCtrl, $"^Q Back to {host}");

    /// <summary>The key hints of the picker at startup. Esc and Ctrl+Q quit.</summary>
    public static Hint Picker { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFile,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Concat(KeyHints.Bound(Key.Esc, "Esc"), KeyHints.Plain("/"), KeyHints.Bound(Key.Q.WithCtrl, "^Q"), KeyHints.Plain(" Quit")));

    /// <summary>The key hints of the picker shown over the main window. Esc goes back to the document, and Ctrl+Q quits.</summary>
    public static Hint OpenPicker { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFile,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Bound(Key.Esc, "Esc Back"),
        KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));
}
