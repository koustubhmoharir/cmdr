using Cleanup.Core.Categories;

namespace Cleanup.Core.Safety;

/// <summary>
/// One item that a category found, with what the guard needs to judge it: its idle time. The items are judged once, when they are found.
/// </summary>
internal sealed record CleanupCandidate(CleanupCategory Category, string Path, TimeSpan Idle);

/// <summary>What the guard learns about an item besides its measurement: the path without links, and whether another user owns it.</summary>
internal readonly record struct ItemFacts(string? PhysicalPath, bool OfOtherUser);
