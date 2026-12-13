namespace Shared.Core;

/// <summary>
/// The outcome of a <see cref="FileJob"/>. <see cref="Done"/> and <see cref="Skipped"/> count the top-level sources that were handled
/// completely, and those where something inside was left by the user's choice. A source with an error counts as neither.
/// <see cref="Created"/> lists the full paths of the top-level items that are now at the destination, so that a UI can select them.
/// </summary>
public sealed record FileJobResult(
    int Done,
    int Skipped,
    IReadOnlyList<FileJobError> Errors,
    bool Cancelled,
    IReadOnlyList<string> Created);
