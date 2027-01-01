using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>
/// The status of a browser pane, in the pieces that are drawn differently: the branch in the repository colour, the text in the colours of its
/// row, and the file type filter's name as a block of the text's own colour.
/// </summary>
/// <param name="Branch">The branch in parentheses, or empty.</param>
/// <param name="Body">The text between the branch and the filter, with the separator before the filter.</param>
/// <param name="Filter">The name of the file type filter, or empty. It ends the status.</param>
internal sealed record BrowserStatus(string Branch, string Body, string Filter)
{
    // The columns the path keeps beside a status that has a branch, and between the branch and the text.
    private const int PathColumns = 18;
    private const string BranchGap = "  ";

    /// <summary>A status of text only.</summary>
    /// <param name="text">The text.</param>
    internal static BrowserStatus Plain(string text) => new(string.Empty, text, string.Empty);

    /// <summary>
    /// The status of a pane of the given width. The branch is cut, and keeps its parentheses, so that the path keeps its room, and is left out when
    /// too little is left for it.
    /// </summary>
    /// <param name="body">The text, with the separator before the filter.</param>
    /// <param name="filter">The name of the filter, or empty.</param>
    /// <param name="branch">The branch of the folder, or null outside a repository.</param>
    /// <param name="width">The columns of the pane.</param>
    internal static BrowserStatus Of(string body, string filter, string? branch, int width)
    {
        int room = Math.Max(0, width - TextWidth.Columns(body + filter) - PathColumns);

        // The room holds the gap and the parentheses, and at least one column of the name.
        string shown = branch is null || room < 5 ? string.Empty : $"({TextWidth.Truncate(branch, room - BranchGap.Length - 2)})";
        return new BrowserStatus(shown, body, filter);
    }

    /// <summary>The status as one text.</summary>
    internal string Full => (Branch.Length > 0 ? Branch + BranchGap : string.Empty) + Body + Filter;

    /// <summary>The columns of the branch and the gap after it, where a click edits the path. Zero without a branch. Counted as columns, since a name can hold wide characters.</summary>
    internal int BranchColumns => Branch.Length > 0 ? TextWidth.Columns(Branch) + BranchGap.Length : 0;

    /// <summary>Draws the status, or the start of it that a narrow row shows, from the driver's position.</summary>
    /// <param name="view">The view that is drawing.</param>
    /// <param name="shown">The full text, or its cut start.</param>
    /// <param name="look">The colours of the text.</param>
    /// <param name="defaults">The terminal's default colours, for a text in them.</param>
    internal void Draw(View view, string shown, Attribute look, Attribute? defaults)
    {
        int branchEnd = Math.Min(Branch.Length, shown.Length);
        int filterStart = Math.Min(Full.Length - Filter.Length, shown.Length);
        view.SetAttribute(look with { Foreground = PickerColors.Repo });
        view.AddStr(shown[..branchEnd]);
        view.SetAttribute(look);
        view.AddStr(shown[branchEnd..filterStart]);
        view.SetAttribute(SelectionColors.OnOwnColor(look with { Style = TextStyle.Bold }, defaults, dimmed: false));
        view.AddStr(shown[filterStart..]);
    }
}

/// <summary>The label of a <see cref="BrowserStatus"/> in the path row. Its text is the whole status.</summary>
internal sealed class BrowserStatusLabel : Label
{
    private BrowserStatus _status = BrowserStatus.Plain(string.Empty);

    /// <summary>Creates an empty label. A branch or a file type can hold an underscore, which is no hot key.</summary>
    internal BrowserStatusLabel() => HotKeySpecifier = new System.Text.Rune('\xffff');

    /// <summary>The status shown.</summary>
    internal BrowserStatus Status
    {
        get => _status;
        set
        {
            if (value == _status) return;
            _status = value;
            Text = value.Full;

            // The pieces can change with the text as it was.
            SetNeedsDraw();
        }
    }

    /// <inheritdoc/>
    protected override bool OnDrawingText(DrawContext? context)
    {
        Move(0, 0);
        _status.Draw(this, _status.Full, GetAttributeForRole(VisualRole.Normal), App?.Driver?.DefaultAttribute);
        return true;
    }
}
