using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Mdedit.Tui;

/// <summary>
/// The outline: a filter field over the headings of the document (see <see cref="FilterListDialog"/>). The field has the focus, and typing filters the
/// list (see <see cref="OutlineFilter"/>). Enter or a double-click goes to the selected heading, and Esc cancels. The list starts on the section the
/// caret is in.
/// </summary>
/// <remarks>
/// <para>
/// The dialog has no buttons, so its result is the chosen heading's start offset, or null when it was cancelled or the filter shows no heading. Typing
/// a filter selects the first row that it leaves.
/// </para>
/// <para>
/// <b>Width.</b> The dialog is as wide as its widest heading needs, so that no label is cut short, but never narrower than <see cref="MinWidth"/>.
/// The width is worked out from all the headings, not from the ones a filter shows, so that filtering does not resize the dialog.
/// </para>
/// </remarks>
internal sealed class OutlineDialog : FilterListDialog
{
    /// <summary>The minimum width: the dialog is at least this wide, and no wider than the screen.</summary>
    internal const int MinWidth = 60;

    // The width of the widest label, in columns, over all the headings.
    private readonly int _widestLabel;

    private OutlineDialog(IApplication app, IReadOnlyList<OutlineEntry> entries, int caret)
        : base(
            app,
            "Outline",
            MinWidth,
            entries.Count,
            OutlineFilter.InitialIndex(entries, caret),
            (filter, _) => OutlineFilter.Rows(entries, filter).Select(row => new FilterRow(row.Index, row.Label)).ToList())
    {
        _widestLabel = entries.Max(entry => TextWidth.Columns(OutlineFilter.Label(entry)));
    }

    /// <summary>
    /// The width the dialog wants: the widest heading's label, with the padding on each side and the border, and never less than
    /// <see cref="MinWidth"/>. The base limits it to the width available, so a long heading is cut only when the screen is too narrow for it.
    /// </summary>
    /// <param name="available">The width available, in columns.</param>
    protected override int DesiredWidth(int available) =>
        Math.Max(MinWidth, _widestLabel + SidePadding + GetAdornmentsThickness().Horizontal);

    /// <summary>
    /// Shows the outline in the scope of <paramref name="from"/> (its tab), and calls <paramref name="done"/> with the start offset of the heading
    /// chosen, or null when it was cancelled. Without a usable scope it runs application-modally, and <paramref name="done"/> is called before
    /// this returns.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the outline, such as the window. May be <c>null</c>.</param>
    /// <param name="entries">The headings, in document order. Must not be empty.</param>
    /// <param name="caret">The caret's offset, which selects the section it is in at the start.</param>
    /// <param name="done">Receives the start offset of the heading chosen, or null.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="entries"/> is empty.</exception>
    public static void Ask(IApplication app, View? from, IReadOnlyList<OutlineEntry> entries, int caret, Action<int?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(done);
        if (entries.Count == 0)
        {
            throw new ArgumentException("The outline needs at least one heading.", nameof(entries));
        }

        DialogScope.Show(app, from, new OutlineDialog(app, entries, caret), dialog =>
            done(dialog.Result is { } index ? entries[index].Start : null));
    }
}
