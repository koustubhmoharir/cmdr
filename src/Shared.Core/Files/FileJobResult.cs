namespace Shared.Core;

/// <summary>
/// The outcome of a <see cref="FileJob"/>. <see cref="Done"/> and <see cref="Skipped"/> count the top-level sources that were handled
/// completely, and those where something inside was left by the user's choice. A source with an error counts as neither.
/// <see cref="Created"/> lists the full paths of the top-level items that are now at the destination, so that a UI can select them.
/// </summary>
/// <remarks>
/// In a Trash job, <see cref="Done"/> counts the sources moved to the Trash, <see cref="Deleted"/> the set-aside sources that were then
/// deleted permanently, and <see cref="Left"/> the set-aside sources the user chose to keep. All counts are of top-level sources.
/// </remarks>
public sealed record FileJobResult(
    int Done,
    int Skipped,
    IReadOnlyList<FileJobError> Errors,
    bool Cancelled,
    IReadOnlyList<string> Created,
    int Deleted = 0,
    int Left = 0)
{
    /// <summary>Existing entries renamed to make room, and source entries placed under a requested new name.</summary>
    public IReadOnlyList<(string From, string To)> Renamed { get; init; } = [];
}
