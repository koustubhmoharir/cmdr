using Shared.Tui;
using Terminal.Gui.Input;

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
}
