using Mdedit.Core;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// The bare keys of read mode: a letter, a digit, a punctuation key, Space or Enter that runs, in read mode, the command that another key runs in
/// view mode. A few are Ctrl letters instead: Ctrl+J and Ctrl+K scroll, and Ctrl+H and Ctrl+L go back and forward (the capitals H and L select).
/// On Unix terminals the driver never gives these two Ctrl letters: Ctrl+H is 0x08, which it reads as Ctrl+Backspace, and Ctrl+J is the line
/// feed 0x0A, which it reads as Ctrl+Enter (many terminals also send Ctrl+Enter as a line feed). So Back has the aliases Ctrl+Backspace and
/// Backspace (the key that also goes back in a browser), and Scroll down has the alias Ctrl+Enter: in read mode Ctrl+Enter scrolls, and Enter
/// follows a link.
/// This table is the one source of those keys: the window translates them (see <c>MainWindow.ReadMode.cs</c>), the read-mode hints row is
/// built from the entries that have a hint (see <see cref="MdeditHints.Read"/>), and the read-mode palette lists them (see
/// <see cref="MdeditHints.ReadCommands"/>).
/// </summary>
/// <remarks>
/// A letter is a typed character, so in read mode the window takes these keys before it refuses typed characters. The modifier keys keep working
/// in read mode as before; the bare keys are only a second way to them. A typed capital is the shifted key (<c>Key.G.WithShift</c> for <c>G</c>),
/// and a shifted key selects as the same key with Shift does in the view (<c>Key.L.WithShift</c> selects right, as Shift+Right does).
/// </remarks>
internal static class ReadKeys
{
    /// <summary>
    /// The entries of Markdown (see <see cref="For"/>). The hints are built from them: the keys and their hint words are the same for every
    /// syntax.
    /// </summary>
    public static IReadOnlyList<ReadKey> All { get; } = For(MarkdownSyntax.Instance);

    /// <summary>
    /// The entries for a syntax, in the order of the palette. The hints are the entries with a hint text, in this order, so the most important comes
    /// first. e shows the editable view, or goes to the source when the syntax cannot edit the view.
    /// </summary>
    /// <param name="syntax">The syntax of the document.</param>
    public static IReadOnlyList<ReadKey> For(IDocumentSyntax syntax) =>
    [
        syntax.CanEditView
            ? new(Key.E, "e", "Editable view", ReadAction.EditableView, Hint: "Edit")
            : new(Key.E, "e", "Edit source", Mapped: MainWindow.ModeKey, Hint: "Edit"),
        new(new Key('/'), "/", "Find", Mapped: Key.F.WithCtrl, Hint: "Find"),
        new(Key.N, "n", "Find next", Mapped: Key.F3),
        new(Key.N.WithShift, "N", "Find previous", Mapped: Key.F3.WithShift),
        new(Key.C, "c", "Copy text", Mapped: Key.C.WithCtrl, Hint: "Copy"),
        new(Key.C.WithShift, "C", DocumentLanguage.CopySourceName(syntax), Mapped: Key.C.WithAlt),
        new(Key.Z, "z", "Toggle fold", Mapped: RenderedView.ToggleFoldKey, Hint: "Fold"),
        new(Key.D0, "0", "Toggle all folds", Mapped: RenderedView.ToggleAllFoldsKey),
        .. Enumerable.Range(1, RenderedView.LevelKeys.Length).Select(level => new ReadKey(
            new Key((char)('0' + level)),
            level.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"Show headings to level {level}",
            Mapped: RenderedView.LevelKeys[level - 1])),
        new(Key.O, "o", "Outline", Mapped: MainWindow.OutlineKey, Hint: "Outline"),
        new(new Key(':'), ":", "Go to line", Mapped: MainWindow.GoToLineKey, Hint: "Line"),
        new(Key.H.WithCtrl, "^H", "Back", Mapped: Key.CursorLeft.WithAlt, Hint: "Back", Aliases: [Key.Backspace, Key.Backspace.WithCtrl]),
        new(Key.L.WithCtrl, "^L", "Forward", Mapped: Key.CursorRight.WithAlt),
        new(Key.H, "h", "Move left", Mapped: Key.CursorLeft),
        new(Key.J, "j", "Move down", Mapped: Key.CursorDown),
        new(Key.K, "k", "Move up", Mapped: Key.CursorUp),
        new(Key.L, "l", "Move right", Mapped: Key.CursorRight),
        new(Key.H.WithShift, "H", "Select left", Mapped: Key.CursorLeft.WithShift),
        new(Key.J.WithShift, "J", "Select down", Mapped: Key.CursorDown.WithShift),
        new(Key.K.WithShift, "K", "Select up", Mapped: Key.CursorUp.WithShift),
        new(Key.L.WithShift, "L", "Select right", Mapped: Key.CursorRight.WithShift),
        new(Key.W, "w", "Next word", Mapped: Key.CursorRight.WithCtrl),
        new(Key.B, "b", "Previous word", Mapped: Key.CursorLeft.WithCtrl),
        new(Key.W.WithShift, "W", "Select next word", Mapped: Key.CursorRight.WithCtrl.WithShift),
        new(Key.B.WithShift, "B", "Select previous word", Mapped: Key.CursorLeft.WithCtrl.WithShift),
        new(Key.J.WithCtrl, "^J", "Scroll down", Mapped: RenderedView.ScrollDownKey, Aliases: [Key.Enter.WithCtrl]),
        new(Key.K.WithCtrl, "^K", "Scroll up", Mapped: RenderedView.ScrollUpKey),
        new(Key.Space, "Space", "Page down", Mapped: Key.PageDown),
        new(Key.G, "g", "Document start", Mapped: Key.Home.WithCtrl),
        new(Key.G.WithShift, "G", "Document end", Mapped: Key.End.WithCtrl),
        new(Key.Enter, "Enter", "Follow link", ReadAction.FollowLink, When: ReadWhen.Link),
        new(new Key('<'), "<", "Scroll table left", ReadAction.ScrollTableLeft, When: ReadWhen.Table),
        new(new Key('>'), ">", "Scroll table right", ReadAction.ScrollTableRight, When: ReadWhen.Table),
    ];

    /// <summary>The entry of a bare key or of its alias, or null when the key is not one of read mode's.</summary>
    /// <param name="entries">The entries of the document's syntax (see <see cref="For"/>).</param>
    /// <param name="key">The key typed.</param>
    public static ReadKey? Find(IReadOnlyList<ReadKey> entries, Key key) => entries.FirstOrDefault(entry => entry.Bare == key || (entry.Aliases?.Contains(key) ?? false));
}

/// <summary>What a read-mode key does: the key it stands for, or a command of its own that has no key.</summary>
internal enum ReadAction
{
    /// <summary>The key runs <see cref="ReadKey.Mapped"/>, as its modifier key does in view mode.</summary>
    Key,

    /// <summary>Shows the view in view mode, where the text can be edited (see <see cref="MainWindow.ShowEditableView"/>).</summary>
    EditableView,

    /// <summary>Scrolls the table at the caret to the left, as a press on its left marker does.</summary>
    ScrollTableLeft,

    /// <summary>Scrolls the table at the caret to the right, as a press on its right marker does.</summary>
    ScrollTableRight,

    /// <summary>
    /// Follows the link at the caret, as Ctrl+Enter does in view mode. It is not sent as Ctrl+Enter, because in read mode Ctrl+Enter scrolls (it is
    /// the alias of Ctrl+J).
    /// </summary>
    FollowLink,
}

/// <summary>The read-mode keys that the palette lists only in some places: Enter on a link and the table keys in a table.</summary>
internal enum ReadWhen
{
    /// <summary>Always listed.</summary>
    Always,

    /// <summary>Listed when the caret is on a link.</summary>
    Link,

    /// <summary>Listed when the caret is in a table cell.</summary>
    Table,
}

/// <summary>
/// A read-mode key: the bare key typed, its label, the palette name, and what it does (see <see cref="ReadAction"/>). <paramref name="Mapped"/> is
/// the key that the action runs when <paramref name="Action"/> is <see cref="ReadAction.Key"/>. <paramref name="Hint"/> is the word after the
/// label in the hints row, or null when the key has no hint.
/// </summary>
/// <param name="Bare">The key typed in read mode.</param>
/// <param name="KeyText">The label of the key, as the palette and the hints show it.</param>
/// <param name="Name">The palette name of the command.</param>
/// <param name="Action">What the key does.</param>
/// <param name="Mapped">The key the action runs, for <see cref="ReadAction.Key"/>.</param>
/// <param name="Hint">The word of the hints row, or null.</param>
/// <param name="When">When the palette lists the command.</param>
/// <param name="Aliases">Other keys that run the same command in read mode, or null; not shown in the hints or the palette. They are the keys
/// that the driver makes of the bare key on Unix terminals (see the class summary).</param>
internal sealed record ReadKey(
    Key Bare,
    string KeyText,
    string Name,
    ReadAction Action = ReadAction.Key,
    Key? Mapped = null,
    string? Hint = null,
    ReadWhen When = ReadWhen.Always,
    IReadOnlyList<Key>? Aliases = null);
