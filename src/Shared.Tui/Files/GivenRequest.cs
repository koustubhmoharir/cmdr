namespace Shared.Tui.Files;

/// <summary>
/// What the owner's rows of a name find depend on, as <see cref="FileListView.GivenSource"/> is asked for them.
/// </summary>
/// <param name="Terms">The words of the find, or blank in an empty find.</param>
/// <param name="Scope">The folder the find searches, which narrowing changes (see <see cref="FileListView.Narrow"/>).</param>
/// <param name="Hidden">The full paths of the folders hidden from the find.</param>
public sealed record GivenRequest(string Terms, string Scope, IReadOnlyList<string> Hidden);
