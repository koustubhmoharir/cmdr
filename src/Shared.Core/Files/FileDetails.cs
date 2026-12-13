namespace Shared.Core;

/// <summary>
/// The platform details of an entry that a file browser shows beyond its common columns. A field is null when the platform does not give
/// it, or when it could not be read. See <see cref="FileDetailsReader"/>.
/// </summary>
/// <param name="Permissions">The permissions as ls shows them: ten characters, such as <c>-rw-r--r--</c>. Linux only.</param>
/// <param name="Owner">The owner and the group as <c>user:group</c>, by name where the system has one. Linux only.</param>
/// <param name="IsBlocked">
/// True when the file was downloaded from the internet and is marked so, that is, its Zone.Identifier stream has zone 3 or 4. Windows only,
/// and null for a folder.
/// </param>
public sealed record FileDetails(string? Permissions, string? Owner, bool? IsBlocked);
