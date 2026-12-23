using Shared.Core;
using Shared.Tui;

namespace Termex;

/// <summary>Reads the nearest repository's HEAD without invoking Git.</summary>
internal static class BrowserGitMetadata
{
    internal static string? Branch(string folder)
    {
        try
        {
            string? root = RepoRoot.Nearest(folder, RepoRoot.HasGitEntry);
            if (root is null) return null;
            string marker = Path.Combine(root, ".git");
            string gitDirectory = marker;
            if (!Directory.Exists(marker))
            {
                string? line = ReadSmall(marker);
                if (line is null || !line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase)) return null;
                string target = line[7..].Trim();
                if (target.Length == 0 || target.Any(char.IsControl)) return null;
                gitDirectory = Path.GetFullPath(target, root);
            }
            string? head = ReadSmall(Path.Combine(gitDirectory, "HEAD"));
            if (head is null) return null;
            head = head.Trim();
            if (head.Any(char.IsControl)) return null;
            const string prefix = "ref: refs/heads/";
            if (head.StartsWith(prefix, StringComparison.Ordinal))
                return head.Length > prefix.Length ? head[prefix.Length..] : null;
            return head.Length >= 7 && head.All(Uri.IsHexDigit) ? head[..7] : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return null; }
    }

    private static string? ReadSmall(string path)
    {
        // Browsing an arbitrary directory must never open a pipe or device as metadata.
        if (OperatingSystem.IsLinux() && FileIdentity.TryGet(path) is null) return null;
        using var reader = new StreamReader(path);
        char[] buffer = new char[4097];
        int count = reader.ReadBlock(buffer, 0, buffer.Length);
        return count == buffer.Length ? null : new string(buffer, 0, count);
    }
}
