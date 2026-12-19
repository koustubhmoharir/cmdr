using Shared.Tui;
using Terminal.Gui.Input;

namespace Cfgedit.Tui;

/// <summary>
/// The key hints of the tree and of the schema picker, as data: the text each shows, and the keys its labels perform when clicked (see
/// <see cref="KeyHints"/>). The texts are built from their parts, so the data and the text cannot differ.
/// </summary>
internal static class CfgeditHints
{
    // The tree's hints: the left part of every tree variant, before the hints that the schema state adds. An editor that is not nested has Ctrl+O,
    // which shows the host's file browser (see the hosting notes in docs/hosted-cfgedit-design.md, section 4); a nested editor does not, so the nested
    // list has no ^O.
    // T Table is shown only when the cursor's node can be shown as a table. Declared before the variants, as the static initialisers run in order.
    private static Hint TreeCoreFor(bool hosted, bool table)
    {
        // The left text is cut at its right end on narrow terminals (see HintsLine), so the hints at the end go first. At 80 columns everything
        // up to ^O Browse fits, and ^Z Undo is cut.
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
        hints.Add(KeyHints.Bound(Key.E.WithAlt, "Alt+E Text"));
        hints.Add(KeyHints.Bound(Key.Tab, "Tab Next"));
        if (!hosted)
        {
            hints.Add(KeyHints.Bound(Key.O.WithCtrl, "^O Browse"));
        }

        hints.Add(KeyHints.Bound(Key.Z.WithCtrl, "^Z Undo"));
        hints.Add(KeyHints.Bound(Key.S.WithCtrl, "^S Save"));
        hints.Add(KeyHints.Bound(Key.Delete, "Del Delete"));
        hints.Add(KeyHints.Bound(Key.Enter, "Enter Edit"));
        return KeyHints.Join([.. hints]);
    }

    // Ctrl+K opens the schema picker. It is the last hint of every tree variant, so it is the first one cut on a narrow row.
    private static Hint Schema { get; } = KeyHints.Bound(Key.K.WithCtrl, "^K Schema");

    // Shift+F1 shows the file's path (the file path menu). It is the rarest key of the row, so it is declared with the schema hint and is the last
    // hint of every tree variant: a narrow row cuts it first, before Ctrl+K and the problem and help hints.
    private static Hint FilePath { get; } = KeyHints.Bound(MainWindow.FilePathKey, "⇧F1 Path");

    // One tree variant: the core, then the problem and help hints that apply, then Ctrl+K when the schema can be picked, then Shift+F1 last. A
    // nested or embedded editor has the host's schema, so it has no picker and no Ctrl+K.
    private static Hint TreeWith(bool hosted, bool picker, bool problems, bool help, bool table)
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

        if (picker)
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
    public static Hint Tree(bool problems, bool help, bool table) => TreeWith(hosted: false, picker: true, problems, help, table);

    /// <summary>
    /// The nested tree's hints for the given problems and help: as the tree's, with no Ctrl+O and no Ctrl+K (the file is the host's, and its
    /// schema is forced).
    /// </summary>
    /// <param name="problems">The document has schema problems: F8 is shown.</param>
    /// <param name="help">The schema can say what it knows about the place: F1 is shown.</param>
    /// <param name="table">The cursor's node can be shown as a table: T Table is shown.</param>
    public static Hint Hosted(bool problems, bool help, bool table) => TreeWith(hosted: true, picker: false, problems, help, table);

    /// <summary>
    /// The embedded tree's hints for the given problems and help: as the tree's, with Ctrl+O (it works as in a tab) and no Ctrl+K, since the
    /// schema is the host's and forced.
    /// </summary>
    /// <param name="problems">The document has schema problems: F8 is shown.</param>
    /// <param name="help">The schema can say what it knows about the place: F1 is shown.</param>
    /// <param name="table">The cursor's node can be shown as a table: T Table is shown.</param>
    public static Hint Embedded(bool problems, bool help, bool table) => TreeWith(hosted: false, picker: false, problems, help, table);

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
        KeyHints.Bound(Key.E.WithAlt, "Alt+E Tree"),
        KeyHints.Bound(Key.S.WithCtrl, "^S Save"),
        KeyHints.Bound(Key.F.WithCtrl, "^F Find"));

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

    /// <summary>
    /// The right part of the hints while no field is open: the palette's key, then the quit key. While a field is open the palette is not
    /// available, and the right part is <see cref="Quit"/> alone.
    /// </summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, Quit);

    /// <summary>The quit key of a hosted editor: it leaves the editor for the host, which is named (Ctrl+Q does the same as Quit).</summary>
    /// <param name="host">The host's name, as the title shows it.</param>
    public static Hint HostedQuit(string host) => KeyHints.Bound(Key.Q.WithCtrl, $"^Q Back to {host}");

    /// <summary>The right part of a hosted editor's hints while no field is open: the palette's key, then the quit key that goes back to the host.</summary>
    /// <param name="host">The host's name, as the title shows it.</param>
    public static Hint HostedRight(string host) => KeyHints.Join(CommandPalette.Hint, HostedQuit(host));

    /// <summary>
    /// The right part of an embedded editor's hints while no field is open: the key that goes back to the tab, the palette's key, then the quit
    /// key, which quits as in a tab.
    /// </summary>
    /// <param name="backTo">The place F4 goes back to, such as <c>commands</c>.</param>
    public static Hint EmbeddedRight(string backTo) => KeyHints.Join(KeyHints.Bound(Key.F4, $"F4 Back to {backTo}"), CommandPalette.Hint, Quit);

    /// <summary>
    /// The commands of the palette in the tree, in the order they are listed. Each is one of the keys of the tree (see <see cref="TreeView"/> and
    /// <see cref="MainWindow"/>), with its key's text as the hints show it. A flag adds its commands: <paramref name="problems"/> the problem commands,
    /// <paramref name="help"/> Help, <paramref name="table"/> Show as table, and <paramref name="xml"/> the attribute commands. A tree that is not
    /// nested or embedded has Schema; one that is not nested has Browse files. A nested tree has neither, and its quit command goes back to the host.
    /// An embedded tree has Back to the tab (F4) before its quit command.
    /// </summary>
    /// <param name="host">The host's name when the editor is nested in a host, else null.</param>
    /// <param name="backTo">The place F4 goes back to when the editor is embedded in a tab, else null.</param>
    /// <param name="problems">The document has schema problems.</param>
    /// <param name="help">The schema can say what it knows about the place.</param>
    /// <param name="table">The cursor's node can be shown as a table.</param>
    /// <param name="xml">The document is XML.</param>
    public static IReadOnlyList<PaletteCommand> TreeCommands(string? host, string? backTo, bool problems, bool help, bool table, bool xml)
    {
        var commands = new List<PaletteCommand>
        {
            new("Edit", Key.Enter, "Enter"),
            new("Edit multi-line", Key.Enter.WithCtrl, "^Enter"),
            new("Add after", (Key)'a', "a"),
            new("Insert before", (Key)'i', "i"),
            new("Add child at end", (Key)'A', "A"),
            new("Add child at start", (Key)'I', "I"),
        };
        if (xml)
        {
            commands.Add(new PaletteCommand("Add attribute", (Key)'+', "+"));
        }

        commands.Add(new PaletteCommand("Duplicate", (Key)'d', "d"));
        commands.Add(new PaletteCommand("Delete", Key.Delete, "Del"));
        commands.Add(new PaletteCommand("Change type", (Key)'t', "t"));
        if (table)
        {
            commands.Add(new PaletteCommand("Show as table", (Key)'T', "T"));
        }

        commands.Add(new PaletteCommand("Move up", Key.CursorUp.WithAlt, "Alt+↑"));
        commands.Add(new PaletteCommand("Move down", Key.CursorDown.WithAlt, "Alt+↓"));
        commands.Add(new PaletteCommand("Move up into or out of a container", Key.CursorUp.WithAlt.WithShift, "Alt+⇧↑"));
        commands.Add(new PaletteCommand("Move down into or out of a container", Key.CursorDown.WithAlt.WithShift, "Alt+⇧↓"));
        if (xml)
        {
            commands.Add(new PaletteCommand("Move attribute left", Key.CursorLeft.WithAlt, "Alt+←"));
            commands.Add(new PaletteCommand("Move attribute right", Key.CursorRight.WithAlt, "Alt+→"));
        }

        commands.Add(new PaletteCommand("Next editable", Key.Tab, "Tab"));
        commands.Add(new PaletteCommand("Previous editable", Key.Tab.WithShift, "⇧Tab"));
        commands.Add(new PaletteCommand("Toggle fold", Key.Space, "Space"));
        commands.Add(new PaletteCommand("Expand all below", (Key)'*', "*"));
        commands.Add(new PaletteCommand("Collapse parent", (Key)'-', "-"));
        commands.Add(new PaletteCommand("Toggle all folds", Key.D0.WithAlt, "Alt+0"));
        commands.Add(new PaletteCommand("Find", (Key)'/', "/"));
        commands.Add(new PaletteCommand("Find next", Key.F3, "F3"));
        commands.Add(new PaletteCommand("Find previous", Key.F3.WithShift, "⇧F3"));
        commands.Add(new PaletteCommand("Copy value", (Key)'c', "c"));
        commands.Add(new PaletteCommand("Copy path", (Key)'Y', "Y"));
        if (problems)
        {
            commands.Add(new PaletteCommand("Next problem", Key.F8, "F8"));
            commands.Add(new PaletteCommand("Previous problem", Key.F8.WithShift, "⇧F8"));
            commands.Add(new PaletteCommand("List problems", (Key)'!', "!"));
        }

        if (help)
        {
            commands.Add(new PaletteCommand("Help", Key.F1, "F1"));
        }

        commands.Add(new PaletteCommand("Undo", Key.Z.WithCtrl, "^Z"));
        commands.Add(new PaletteCommand("Redo", Key.Y.WithCtrl, "^Y"));
        commands.Add(new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
        commands.Add(new PaletteCommand("Text mode", Key.E.WithAlt, "Alt+E"));
        if (host is null && backTo is null)
        {
            commands.Add(new PaletteCommand("Schema", Key.K.WithCtrl, "^K"));
        }

        if (host is null)
        {
            commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        }

        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        AddBack(commands, backTo);
        commands.Add(QuitCommand(host));
        return commands;
    }

    /// <summary>
    /// The commands of the palette in the table editor, in the order they are listed: the rows and cells, then Help when <paramref name="help"/>,
    /// Back to tree, the window's commands, and Back to the tab when embedded. A table that is not nested has Browse files.
    /// </summary>
    /// <param name="help">The schema can say what it knows about the place (see the tree's Help).</param>
    /// <param name="host">The host's name when the editor is nested in a host, else null.</param>
    /// <param name="backTo">The place F4 goes back to when the editor is embedded in a tab, else null.</param>
    public static IReadOnlyList<PaletteCommand> TableCommands(bool help, string? host, string? backTo)
    {
        var commands = new List<PaletteCommand>
        {
            new("Edit", Key.Enter, "Enter"),
            new("Edit multi-line", Key.Enter.WithCtrl, "^Enter"),
            new("Add row after", (Key)'a', "a"),
            new("Insert row before", (Key)'i', "i"),
            new("Duplicate row", (Key)'d', "d"),
            new("Clear cell or delete row", Key.Delete, "Del"),
            new("Move row up", Key.CursorUp.WithAlt, "Alt+↑"),
            new("Move row down", Key.CursorDown.WithAlt, "Alt+↓"),
            new("Copy value", (Key)'c', "c"),
            new("Copy path", (Key)'Y', "Y"),
        };
        if (help)
        {
            commands.Add(new PaletteCommand("Help", Key.F1, "F1"));
        }

        commands.Add(new PaletteCommand("Back to tree", Key.Esc, "Esc"));
        commands.Add(new PaletteCommand("Undo", Key.Z.WithCtrl, "^Z"));
        commands.Add(new PaletteCommand("Redo", Key.Y.WithCtrl, "^Y"));
        commands.Add(new PaletteCommand("Save", Key.S.WithCtrl, "^S"));
        commands.Add(new PaletteCommand("Text mode", Key.E.WithAlt, "Alt+E"));
        if (host is null)
        {
            commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        }

        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        AddBack(commands, backTo);
        commands.Add(QuitCommand(host));
        return commands;
    }

    /// <summary>The commands of the palette in text mode, in the order they are listed. A text view that is not nested has Browse files.</summary>
    /// <param name="host">The host's name when the editor is nested in a host, else null.</param>
    /// <param name="backTo">The place F4 goes back to when the editor is embedded in a tab, else null.</param>
    public static IReadOnlyList<PaletteCommand> TextCommands(string? host, string? backTo)
    {
        var commands = new List<PaletteCommand>
        {
            new("Parse", Key.F5, "F5"),
            new("Tree", Key.E.WithAlt, "Alt+E"),
            new("Save", Key.S.WithCtrl, "^S"),
            new("Find", Key.F.WithCtrl, "^F"),
            new("Find next", Key.F3, "F3"),
            new("Find previous", Key.F3.WithShift, "⇧F3"),
        };
        if (host is null)
        {
            commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        }

        commands.Add(new PaletteCommand("File path", MainWindow.FilePathKey, "⇧F1"));
        AddBack(commands, backTo);
        commands.Add(QuitCommand(host));
        return commands;
    }

    // The command that goes back to the tab, before the quit command, when the editor is embedded in one (F4, as the key does).
    private static void AddBack(List<PaletteCommand> commands, string? backTo)
    {
        if (backTo is not null)
        {
            commands.Add(new PaletteCommand($"Back to {backTo}", Key.F4, "F4"));
        }
    }

    // The last command of every list: Quit, or Back to the host when the editor is nested in one (the key is Ctrl+Q either way).
    private static PaletteCommand QuitCommand(string? host) => host is null
        ? new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q")
        : new PaletteCommand($"Back to {host}", Key.Q.WithCtrl, "^Q");
}
