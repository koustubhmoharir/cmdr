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
/// <param name="UserStanding">Whether the owner is the current user, another user, or root. Linux only, and null when unknown.</param>
/// <param name="GroupStanding">
/// Whether the group is one the current process is in, another group, or root. Linux only, and null when unknown.
/// </param>
public sealed record FileDetails(
    string? Permissions,
    string? Owner,
    bool? IsBlocked,
    OwnerStanding? UserStanding = null,
    OwnerStanding? GroupStanding = null);

/// <summary>
/// How an owner or a group stands with the current process, by its id: the process's own, another one, or root (id 0). Root is decided first, so
/// root is root also when the current process is root or in group 0.
/// </summary>
public enum OwnerStanding
{
    /// <summary>The current user, or a group the current process is in.</summary>
    Own,

    /// <summary>Any other user or group.</summary>
    Other,

    /// <summary>Id 0: root, or the group of root.</summary>
    Root,
}
