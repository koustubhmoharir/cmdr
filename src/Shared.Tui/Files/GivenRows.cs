namespace Shared.Tui.Files;

/// <summary>
/// The owner's answer to a <see cref="GivenRequest"/>: its rows, the header above the results of a find with words, and the text shown when an empty
/// find has no rows.
/// </summary>
/// <param name="Rows">The rows, in the order they are shown, depth first (see <see cref="GivenRow"/>).</param>
/// <param name="FoundLabel">The text before the header's path, such as <c>Found in </c>. It is drawn in the normal foreground.</param>
/// <param name="FoundHeader">The path of the header above the results, such as <c>~/src/cmdr</c>. Its last part is drawn in the folder colour.</param>
/// <param name="EmptyText">The text shown in place of the rows of an empty find that has none, such as <c>No recent files.</c></param>
public sealed record GivenRows(IReadOnlyList<GivenRow> Rows, string FoundLabel, string FoundHeader, string EmptyText);
