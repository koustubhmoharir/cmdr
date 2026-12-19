using Shared.Core;

namespace Cleanup.Core;

/// <summary>Compares paths the way the file system does, with the separator of the system.</summary>
internal static class CleanupPaths
{
    /// <summary>Whether the child path is the parent or lies below it.</summary>
    public static bool IsSameOrInside(string child, string parent) =>
        PathComparison.Comparer.Equals(child, parent) || IsInside(child, parent);

    /// <summary>Whether the child path lies below the parent. A path is not inside itself.</summary>
    public static bool IsInside(string child, string parent)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(parent);
        string prefix = parent.EndsWith(Path.DirectorySeparatorChar) ? parent : trimmed + Path.DirectorySeparatorChar;
        return child.Length > prefix.Length && PathComparison.Comparer.Equals(child[..prefix.Length], prefix);
    }

    /// <summary>Whether the two paths are the same, ignoring a separator at the end.</summary>
    public static bool Same(string first, string second) =>
        PathComparison.Comparer.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second));
}
