namespace Shared.Core;

/// <summary>An entry that an extraction would leave out. <see cref="Name"/> is the name the archive gives it, and <see cref="Reason"/> says why, for the user.</summary>
public sealed record ArchiveRefusal(string Name, string Reason);
