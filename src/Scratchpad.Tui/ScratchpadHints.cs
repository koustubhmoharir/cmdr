using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>The key hints of a scratchpad: the few keys that matter where the cursor is.</summary>
internal static class ScratchpadHints
{
    private static readonly Hint Outline = KeyHints.Bound(PadWindow.OutlineKey, "Alt+O Outline");
    private static readonly Hint Back = KeyHints.Bound(Key.Esc, "Esc Back");
    private static readonly Hint Caption = KeyHints.Bound(Key.F2, "F2 Caption");
    private static readonly Hint Find = KeyHints.Bound(PadWindow.FindKey, "^F Find");

    /// <summary>The keys that format a text, an item or a cell: wherever they work, as the same group.</summary>
    private static readonly Hint Formatting = KeyHints.Join(
        KeyHints.Bound(PadWindow.BoldKey, "^B Bold"),
        KeyHints.Bound(PadWindow.ItalicKey, "^I Italic"),
        KeyHints.Bound(PadWindow.InlineCodeKey, "^' Code"),
        KeyHints.Bound(PadWindow.ColorKey, "Alt+B Color"));

    public static Hint Canvas { get; } = KeyHints.Join(
        KeyHints.Plain("Type to write"),
        KeyHints.Bound(PadWindow.NewKey, "Alt+; New block"),
        KeyHints.Bound(Key.Tab, "Tab Next block"),
        Outline,
        Find);

    public static Hint Edge { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Onto block"),
        KeyHints.Plain("⇧←↑→↓ Resize"),
        Caption,
        Outline);

    /// <summary>An edge that Shift+Enter fits to content: a right or bottom one.</summary>
    public static Hint FitEdge { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Onto block"),
        KeyHints.Plain("⇧←↑→↓ Resize"),
        KeyHints.Bound(Key.Enter.WithShift, "⇧Enter Fit"),
        Caption,
        Outline);

    public static Hint Block { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Go in"),
        KeyHints.Plain("⇧←↑→↓ Move"),
        Caption,
        KeyHints.Bound(Key.Delete, "Del Remove"),
        Outline,
        Find);

    public static Hint Item { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Edit"),
        KeyHints.Bound(PadWindow.NewKey, "Alt+; New item"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        KeyHints.Plain("Alt+↑↓ Move"),
        KeyHints.Bound(Key.Tab, "Tab Level"),
        Back,
        Formatting);

    public static Hint Cell { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Edit"),
        KeyHints.Bound(PadWindow.NewKey, "Alt+; New row"),
        KeyHints.Bound(PadWindow.NewColumnKey, "^; New column"),
        KeyHints.Bound(Key.Delete, "Del Clear"),
        KeyHints.Bound(PadWindow.RemoveRowKey, "Alt+Del Remove row"),
        KeyHints.Plain("Alt+←↑→↓ Move"),
        Back,
        Formatting);

    public static Hint InText { get; } = KeyHints.Join(
        Back,
        Formatting,
        KeyHints.Bound(Key.Tab, "Tab Indent"),
        Caption);

    public static Hint InItem { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter New item"),
        KeyHints.Bound(Key.Enter.WithShift, "⇧Enter New line"),
        KeyHints.Bound(Key.Tab, "Tab Level"),
        Back,
        Formatting);

    public static Hint InCell { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Cell below"),
        KeyHints.Bound(Key.Enter.WithShift, "⇧Enter New line"),
        KeyHints.Bound(Key.Tab, "Tab Next cell"),
        Back,
        Formatting);

    /// <summary>The field of a caption: Enter writes the caption, and Esc keeps the one it had.</summary>
    public static Hint CaptionField { get; } = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Apply"),
        KeyHints.Bound(Key.Esc, "Esc Cancel"));

    /// <summary>The palette's key and the quit key, at the right edge.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <param name="cursor">The cursor.</param>
    /// <param name="canFit">Whether the cursor is on an edge that Shift+Enter fits to its content.</param>
    public static Hint For(PadCursor cursor, bool canFit) => cursor switch
    {
        CanvasCursor => Canvas,
        EdgeCursor => canFit ? FitEdge : Edge,
        OnBlockCursor => Block,
        ItemCursor => Item,
        GridCursor => Cell,
        TextCursor { Place.Kind: TextPlaceKind.Item } => InItem,
        TextCursor { Place.Kind: TextPlaceKind.Cell } => InCell,
        _ => InText,
    };
}
