using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex;

/// <summary>
/// The hints row of the browser, its previews and finds, and the archive tab: the actions of what is shown at the left, and at the right the same
/// menu keys everywhere. A narrow row drops hints by priority.
/// </summary>
internal static class PaneHints
{
    internal static readonly Hint ItemMenu = KeyHints.Bound(Key.F10, "F10 Item");
    internal static readonly Hint FolderMenu = KeyHints.Bound(Key.F10.WithShift, "⇧F10 Folder");
    internal static readonly Hint PreviewMenu = KeyHints.Bound(Key.F10, "F10 Menu");
    private static readonly Hint Tabs = KeyHints.Bound(Key.T.WithAlt, "Alt+T Tabs");

    /// <summary>
    /// Shows the hints that fit. The priority, highest first, is: ^P, the first of the menu keys (<paramref name="menus"/>, as the row shows them), the
    /// first <paramref name="stateHints"/> left hints, the other menu keys, the left hints before <paramref name="beforeTabs"/>, Alt+T, then the other
    /// left hints. The first hint that does not fit ends the row, so the left side is dropped from its end only.
    /// </summary>
    /// <param name="line">The hints line.</param>
    /// <param name="left">The actions, in the order shown.</param>
    /// <param name="stateHints">How many of the first actions belong to what is shown now, and so come before the second menu key in priority.</param>
    /// <param name="beforeTabs">How many of the actions come before Alt+T in priority.</param>
    /// <param name="menus">The menu hints at the right, before ^P.</param>
    internal static void Show(HintsLine line, IReadOnlyList<Hint> left, int stateHints, int beforeTabs, params Hint[] menus)
    {
        stateHints = Math.Clamp(stateHints, 0, left.Count);
        beforeTabs = Math.Clamp(beforeTabs, stateHints, left.Count);
        Hint[] priority =
        [
            CommandPalette.Hint, .. menus.Take(1), .. left.Take(stateHints), .. menus.Skip(1),
            .. left.Take(beforeTabs).Skip(stateHints), Tabs, .. left.Skip(beforeTabs),
        ];
        int remaining = line.Viewport.Width;
        var fit = new HashSet<Hint>(ReferenceEqualityComparer.Instance);
        foreach (Hint hint in priority)
        {
            int width = TextWidth.Columns(hint.Text) + (fit.Count > 0 ? KeyHints.Separator.Length : 0);
            if (width > remaining) break;
            remaining -= width;
            fit.Add(hint);
        }

        Hint[] right = [.. menus, CommandPalette.Hint, Tabs];
        line.Show(KeyHints.Join([.. left.Where(fit.Contains)]), KeyHints.Join([.. right.Where(fit.Contains)]));
    }
}
