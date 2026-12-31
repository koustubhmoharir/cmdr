using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex;

internal static class TextEditorHints
{
    public static Hint Edit { get; } = Editing(false);
    public static Hint Code { get; } = Editing(true);

    private static Hint Editing(bool code)
    {
        var hints = new List<Hint>
        {
            KeyHints.Bound(TextEditorView.SaveKey, "^S Save"),
            KeyHints.Bound(TextEditorView.FindKey, "^F Find"),
            KeyHints.Bound(TextEditorView.ReplaceKey, "^R Replace"),
            KeyHints.Bound(Key.W.WithAlt, "Alt+W Wrap")
        };
        if (code)
        {
            hints.Add(KeyHints.Bound(Key.Z.WithAlt, "Alt+Z Fold"));
            hints.Add(KeyHints.Bound(Key.O.WithAlt, "Alt+O Outline"));
        }
        hints.Add(KeyHints.Bound(TextEditorView.GoToLineKey, "^G Go to line"));
        hints.Add(KeyHints.Bound(TextEditorView.LineNumbersKey, "Alt+L Lines"));
        return KeyHints.Join([.. hints]);
    }

    /// <summary>The hints of a read-only view: the keys that read the text, without the ones that change it.</summary>
    public static Hint ReadOnly { get; } = KeyHints.Join(
        KeyHints.Bound(TextEditorView.FindKey, "^F Find"),
        KeyHints.Bound(Key.W.WithAlt, "Alt+W Wrap"),
        KeyHints.Bound(TextEditorView.GoToLineKey, "^G Go to line"),
        KeyHints.Bound(TextEditorView.LineNumbersKey, "Alt+L Lines"));

    /// <summary>The context menu, command palette and quit hints stay at the right edge.</summary>
    public static Hint Right { get; } = KeyHints.Join(
        KeyHints.Bound(Key.F10, "F10 Menu"),
        CommandPalette.Hint,
        KeyHints.Bound(TextEditorView.QuitKey, "^Q Quit"));

    /// <summary>
    /// The commands of the palette: the keys of the hints, then Copy file path… (the workspace's menu), then Quit.
    /// </summary>
    public static IReadOnlyList<PaletteCommand> Commands(Action? copyPath = null, Action? chooseLanguage = null) =>
    [
        new("Context menu", Key.F10, "F10"),
        new("Find", TextEditorView.FindKey, "^F"),
        new("Find next", TextEditorView.FindNextKey, "F3"),
        new("Find previous", TextEditorView.FindPreviousKey, "⇧F3"),
        new("Replace", TextEditorView.ReplaceKey, "^R"),
        new("Word wrap", Key.W.WithAlt, "Alt+W"),
        new("Go to line", TextEditorView.GoToLineKey, "^G"),
        new("Line numbers", TextEditorView.LineNumbersKey, "Alt+L"),
        LanguageCommand(chooseLanguage),
        new("Undo", TextEditorView.UndoKey, "^Z"),
        new("Redo", TextEditorView.RedoKey, "^Y"),
        new("Save", TextEditorView.SaveKey, "^S"),
        IEditorHostFilePath.Command(copyPath),
        new("Quit", TextEditorView.QuitKey, "^Q"),
    ];

    /// <summary>The commands of the palette of a read-only view: the commands of <see cref="Commands"/> that do not change the text.</summary>
    public static IReadOnlyList<PaletteCommand> ReadOnlyCommands(Action? copyPath = null, Action? chooseLanguage = null) =>
    [
        new("Context menu", Key.F10, "F10"),
        new("Find", TextEditorView.FindKey, "^F"),
        new("Find next", TextEditorView.FindNextKey, "F3"),
        new("Find previous", TextEditorView.FindPreviousKey, "⇧F3"),
        new("Word wrap", Key.W.WithAlt, "Alt+W"),
        new("Go to line", TextEditorView.GoToLineKey, "^G"),
        new("Line numbers", TextEditorView.LineNumbersKey, "Alt+L"),
        LanguageCommand(chooseLanguage),
        IEditorHostFilePath.Command(copyPath),
        new("Quit", TextEditorView.QuitKey, "^Q"),
    ];

    private static PaletteCommand LanguageCommand(Action? choose) => new(SyntaxChoices.CommandName, choose ?? (() => { }));
}
