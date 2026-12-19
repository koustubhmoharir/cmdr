using Cleanup.Core.Categories;

namespace Cleanup.Core.Safety;

/// <summary>
/// One item that a category found, with what the guard needs to judge it: its idle time, and the identity it had when it was found (null when
/// the item has not been seen yet, so any entry at the path matches). Deletion gives the guard the identity from the scan, so an entry that was
/// replaced in between is refused.
/// </summary>
internal sealed record CleanupCandidate(CleanupCategory Category, string Path, TimeSpan Idle, string? ExpectedIdentity);
