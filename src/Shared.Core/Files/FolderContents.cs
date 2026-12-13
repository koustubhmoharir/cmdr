namespace Shared.Core;

/// <summary>
/// The result of reading one folder. <paramref name="Error"/> is a message for the user when the folder could not be read, and then
/// <paramref name="Entries"/> holds the entries read before the failure, which may be none. A null error means every entry was read.
/// </summary>
public sealed record FolderContents(string Folder, IReadOnlyList<FolderEntry> Entries, string? Error);
