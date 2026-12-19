namespace Cleanup.Core;

/// <summary>The systems the cleanup knows: the scan and the categories are chosen by the platform they run on.</summary>
public enum PlatformKind
{
    Linux,
    Windows,

    /// <summary>Any other system. No category exists on it.</summary>
    Other,
}
