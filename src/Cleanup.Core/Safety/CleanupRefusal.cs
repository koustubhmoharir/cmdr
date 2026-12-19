namespace Cleanup.Core.Safety;

/// <summary>Why the guard refused an item.</summary>
public enum RefusalKind
{
    /// <summary>A process uses the item, or something in it, or the platform cannot tell.</summary>
    InUse,

    /// <summary>Something in the item changed within the idle time, or has a time in the future.</summary>
    TooRecent,

    /// <summary>The item is not allowed to go: outside an allowed folder, a link, a mount point, another user's, excluded, or in a repository.</summary>
    Protected,

    /// <summary>Part of the item cannot be read, or lies on another file system.</summary>
    Unreadable,

    /// <summary>The item is not the one that was found, or no longer matches its category.</summary>
    Changed,
}

/// <summary>A refusal: its kind, and a short sentence in plain words that says what the guard found.</summary>
public sealed record CleanupRefusal(RefusalKind Kind, string Text);
