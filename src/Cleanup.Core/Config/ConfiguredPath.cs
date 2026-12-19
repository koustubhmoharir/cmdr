using System.Text.RegularExpressions;

namespace Cleanup.Core.Config;

/// <summary>The three forms a path takes in the configuration: an absolute path of Linux, an absolute path of Windows, or one under the home folder.</summary>
public enum ConfiguredPathKind
{
    /// <summary>An absolute path that starts with <c>/</c>.</summary>
    Unix,

    /// <summary>An absolute path that starts with a drive, <c>C:\</c> or <c>C:/</c>.</summary>
    Windows,

    /// <summary>A path that starts with <c>~/</c>, under the home folder.</summary>
    Home,
}

/// <summary>
/// A path as the configuration wrote it, checked and normalized. It names one system's path or the home folder. A path of the other system is
/// valid, and <see cref="On"/> gives null for it on this system.
/// </summary>
/// <param name="Kind">The form of the path.</param>
/// <param name="Text">
/// The normalized path: a full path for <see cref="ConfiguredPathKind.Unix"/> and <see cref="ConfiguredPathKind.Windows"/> (with the system's
/// separators), and the part after <c>~/</c>, with <c>/</c> separators, for <see cref="ConfiguredPathKind.Home"/>. A <c>*</c> in a folder name
/// stands for any characters of that name, where the setting allows it.
/// </param>
public sealed record ConfiguredPath(ConfiguredPathKind Kind, string Text)
{
    private static readonly Regex WindowsRoot = new(@"^[A-Za-z]:[\\/]", RegexOptions.CultureInvariant);
    private static readonly char[] WindowsInvalid = ['<', '>', ':', '"', '|', '?'];

    /// <summary>
    /// The full path on the given system, or null when the path is of the other system. A home path is joined to <paramref name="homeFolder"/>.
    /// A path with a <c>*</c> is returned as written; the scan expands its folders.
    /// </summary>
    public string? On(PlatformKind platform, string homeFolder)
    {
        return Kind switch
        {
            ConfiguredPathKind.Unix when platform == PlatformKind.Linux => Text,
            ConfiguredPathKind.Windows when platform == PlatformKind.Windows => Text,
            ConfiguredPathKind.Home => Path.Join(homeFolder, Text.Replace('/', Path.DirectorySeparatorChar)),
            _ => null,
        };
    }

    /// <summary>Whether the text starts like an absolute path of either system, or like a home path.</summary>
    public static bool LooksLikePath(string text) =>
        text.StartsWith('/') || text.StartsWith("~/", StringComparison.Ordinal) || WindowsRoot.IsMatch(text);

    /// <summary>
    /// Checks a path from the configuration. Returns null and <paramref name="problem"/> when it is not valid; otherwise the path. Every name
    /// between separators must be non-empty, not <c>.</c> or <c>..</c>, and free of characters that a path of that system cannot hold. A
    /// <c>*</c> is allowed only where <paramref name="allowWildcards"/> is set, and a <c>?</c> never.
    /// </summary>
    public static ConfiguredPath? Parse(string text, bool allowWildcards, out string? problem)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Fail(out problem, "must not be empty");
        }

        if (text.Contains('\0'))
        {
            return Fail(out problem, "must not contain a NUL character");
        }

        if (text.StartsWith("~/", StringComparison.Ordinal))
        {
            return Names(text[2..], '/', ConfiguredPathKind.Home, string.Empty, allowWildcards, windows: false, out problem);
        }

        if (text.StartsWith('/'))
        {
            return Names(text[1..], '/', ConfiguredPathKind.Unix, "/", allowWildcards, windows: false, out problem);
        }

        if (WindowsRoot.IsMatch(text))
        {
            string root = char.ToUpperInvariant(text[0]) + ":\\";
            return Names(text[3..].Replace('/', '\\'), '\\', ConfiguredPathKind.Windows, root, allowWildcards, windows: true, out problem);
        }

        return Fail(
            out problem,
            $"'{text}' is not a path of the configuration: use an absolute path (/x, C:\\x or C:/x), or a path that starts with ~/");
    }

    /// <summary>
    /// Checks the name of an excluded entry that has no path form: one name without separators, which may hold <c>*</c> and <c>?</c>.
    /// </summary>
    public static bool IsName(string text) =>
        text.Length > 0 && text != "." && text != ".." && !text.Contains('\0') && text.IndexOfAny(['/', '\\']) < 0;

    private static ConfiguredPath? Fail(out string? problem, string message)
    {
        problem = message;
        return null;
    }

    private static ConfiguredPath? Names(
        string body, char separator, ConfiguredPathKind kind, string prefix, bool allowWildcards, bool windows, out string? problem)
    {
        problem = null;
        if (body.EndsWith(separator))
        {
            body = body[..^1]; // one separator at the end is allowed
        }

        if (body.Length == 0)
        {
            return Fail(
                out problem,
                kind == ConfiguredPathKind.Home ? "must name a folder under the home folder" : "must not be the root of a drive or of the file system");
        }

        string[] names = body.Split(separator);
        foreach (string name in names)
        {
            if (name.Length == 0)
            {
                return Fail(out problem, "must not contain an empty name between separators");
            }

            if (name is "." or "..")
            {
                return Fail(out problem, $"'{name}' is not allowed: write the path in full");
            }

            if (name.Contains('?') || (name.Contains('*') && !allowWildcards))
            {
                return Fail(out problem, name.Contains('?') ? "a '?' is not allowed in a path" : "a '*' is not allowed here");
            }

            if (windows && name.IndexOfAny(WindowsInvalid) >= 0)
            {
                return Fail(out problem, "contains a character that a file name cannot hold");
            }
        }

        string joined = string.Join(separator, names);
        return new ConfiguredPath(kind, prefix + joined);
    }
}
