using Shared.Tui;
using Terminal.Gui.Input;

namespace Logvu.Tui;

/// <summary>
/// The key hints of the timeline and the detail, as data: the text each shows, and the keys its labels perform when clicked. A hint's text is built from its parts (see <see cref="KeyHints"/>), so the data and the text
/// cannot differ. Pure.
/// </summary>
internal static class LogvuHints
{
    /// <summary>The key hints of the timeline with no selection.</summary>
    public static Hint Timeline { get; } = TimelineFor(selection: false);

    /// <summary>The key hints of the timeline while its selected row has a selection, which <c>c</c> copies.</summary>
    public static Hint TimelineSelection { get; } = TimelineFor(selection: true);

    /// <summary>
    /// The key hints of the timeline: the copy names the event or, with <paramref name="selection"/>, the selection. Ctrl+O is <c>Browse</c>, the
    /// host's file browser.
    /// </summary>
    /// <param name="selection">The selected row has a selection, which <c>c</c> copies.</param>
    public static Hint TimelineFor(bool selection) =>
        TimelineWith(selection ? "c Copy selection" : "c Copy event");

    /// <summary>The key hints of the detail with no selection.</summary>
    public static Hint Detail { get; } = DetailWith("c Copy line");

    /// <summary>The key hints of the detail while it has a selection, which <c>c</c> copies.</summary>
    public static Hint DetailSelection { get; } = DetailWith("c Copy selection");

    /// <summary>
    /// The right part of the hints of the timeline and the detail: the palette's key, then the quit key. Ctrl+Q quits in both, as the window
    /// handles it first.
    /// </summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>
    /// The commands of the timeline, for the command palette, in the order they are shown. <c>selection</c> names the copy as
    /// <c>Copy selection</c> (and <c>c</c> copies the selection).
    /// </summary>
    /// <param name="selection">The selected row has a selection, which <c>c</c> copies.</param>
    public static IReadOnlyList<PaletteCommand> TimelineCommands(bool selection)
    {
        var commands = new List<PaletteCommand>
        {
            new("Open event", Key.Enter, "Enter"),
            new("Filter", (Key)'f', "f"),
            new("Clear filter", (Key)'F', "F"),
            new("Raise minimum level", (Key)'+', "+"),
            new("Lower minimum level", (Key)'-', "-"),
            new("Pause / follow", Key.Space, "Space"),
            new("Newest", Key.End, "End"),
            new(selection ? "Copy selection" : "Copy event", (Key)'c', "c"),
            new("Find", (Key)'/', "/"),
            new("Find next older", (Key)'n', "n"),
            new("Find next newer", (Key)'N', "N"),
            new("Edit config", Key.F4, "F4"),
        };

        commands.Add(new PaletteCommand("Browse files", Key.O.WithCtrl, "^O"));
        commands.Add(new PaletteCommand("Quit", Key.Q.WithCtrl, "^Q"));
        return commands;
    }

    /// <summary>
    /// The commands of the detail, for the command palette, in the order they are shown. <c>selection</c> names the copy as
    /// <c>Copy selection</c> (and <c>c</c> copies the selection).
    /// </summary>
    /// <param name="selection">The detail has a selection, which <c>c</c> copies.</param>
    public static IReadOnlyList<PaletteCommand> DetailCommands(bool selection) =>
    [
        new("Toggle fold", Key.Enter, "Enter/z"),
        new("Toggle all folds", Key.D0.WithAlt, "Alt+0"),
        new("Toggle raw text", (Key)'r', "r"),
        new("Filter on value", (Key)'f', "f"),
        new(selection ? "Copy selection" : "Copy line", (Key)'c', "c"),
        new("Find", (Key)'/', "/"),
        new("Find next", (Key)'n', "n"),
        new("Find previous", (Key)'N', "N"),
        new("First line", Key.Home, "Home"),
        new("Last line", Key.End, "End"),
        new("Edit config", Key.F4, "F4"),
        new("Back", Key.Esc, "←/Esc"),
        new("Quit", Key.Q.WithCtrl, "^Q"),
    ];

    public static Hint JournalTimeline(bool selection) => KeyHints.Join(
        KeyHints.Bound(Key.F5, "F5 Load older"),
        KeyHints.Bound('f', "f Filter"),
        KeyHints.Concat(KeyHints.Bound('-', "-"), KeyHints.Plain("/"), KeyHints.Bound('+', "+"), KeyHints.Plain(" Level")),
        KeyHints.Bound(Key.Space, "Space Pause/follow"),
        KeyHints.Bound('c', selection ? "c Copy selection" : "c Copy event"),
        KeyHints.Bound(Key.End, "End Newest"));

    public static Hint JournalDetail(bool selection) => KeyHints.Join(
        KeyHints.Bound('f', "f Filter on value"), KeyHints.Bound(Key.Enter, "Enter Toggle"),
        KeyHints.Bound('z', "z Fold"), KeyHints.Bound('r', "r Raw"),
        KeyHints.Bound('c', selection ? "c Copy selection" : "c Copy line"), KeyHints.Bound(Key.Esc, "←/Esc Back"));

    private static Hint TimelineWith(string copy) => KeyHints.Join(
        KeyHints.Bound('f', "f Filter"),
        KeyHints.Concat(KeyHints.Bound('-', "-"), KeyHints.Plain("/"), KeyHints.Bound('+', "+"), KeyHints.Plain(" Level")),
        KeyHints.Bound(Key.Space, "Space Pause/follow"),
        KeyHints.Bound('c', copy),
        KeyHints.Bound(Key.End, "End Newest"),
        KeyHints.Bound(Key.F4, "F4 Edit config"),
        KeyHints.Bound(Key.O.WithCtrl, "^O Browse"));

    private static Hint DetailWith(string copy) => KeyHints.Join(
        KeyHints.Bound('f', "f Filter on value"),
        KeyHints.Bound(Key.Enter, "Enter Toggle"),
        KeyHints.Bound('z', "z Fold"),
        KeyHints.Bound('r', "r Raw"),
        KeyHints.Bound('c', copy),
        KeyHints.Bound(Key.F4, "F4 Edit config"),
        KeyHints.Bound(Key.Esc, "←/Esc Back"));
}
