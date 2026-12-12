using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.App;

namespace Mdedit.Tui;

/// <summary>
/// The outline: a filter field over the headings of the document (see <see cref="FilterListDialog"/>). The field has the focus, and typing filters the
/// list (see <see cref="OutlineFilter"/>). Enter or a double-click goes to the selected heading, and Esc cancels. The list starts on the section the
/// caret is in.
/// </summary>
/// <remarks>
/// The dialog has no buttons, so its result is the chosen heading's start offset, or null when it was cancelled or the filter shows no heading. Typing
/// a filter selects the first row that it leaves.
/// </remarks>
internal sealed class OutlineDialog : FilterListDialog
{
    /// <summary>The width limit: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 60;

    private OutlineDialog(IApplication app, IReadOnlyList<OutlineEntry> entries, int caret)
        : base(
            app,
            "Outline",
            MaxWidth,
            entries.Count,
            OutlineFilter.InitialIndex(entries, caret),
            (filter, _) => OutlineFilter.Rows(entries, filter).Select(row => new FilterRow(row.Index, row.Label)).ToList())
    {
    }

    /// <summary>
    /// Shows the outline and returns the start offset of the heading chosen, or null when it was cancelled.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="entries">The headings, in document order. Must not be empty.</param>
    /// <param name="caret">The caret's offset, which selects the section it is in at the start.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="entries"/> is empty.</exception>
    public static int? Ask(IApplication app, IReadOnlyList<OutlineEntry> entries, int caret)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            throw new ArgumentException("The outline needs at least one heading.", nameof(entries));
        }

        using var dialog = new OutlineDialog(app, entries, caret);
        app.Run(dialog);
        return dialog.Result is { } index ? entries[index].Start : null;
    }
}
