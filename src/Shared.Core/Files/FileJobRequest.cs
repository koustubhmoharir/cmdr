namespace Shared.Core;

/// <summary>
/// The work of one <see cref="FileJob"/>. The sources are handled in the order given. <see cref="Destination"/> is the existing folder
/// that receives them, and is null for a delete or a move to the Trash.
/// </summary>
public sealed record FileJobRequest(FileJobKind Kind, IReadOnlyList<string> Sources, string? Destination);
