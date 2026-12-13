namespace Shared.Core;

/// <summary>One item that could not be handled. <see cref="Message"/> is for the user and names the item.</summary>
public sealed record FileJobError(string Path, string Message);
