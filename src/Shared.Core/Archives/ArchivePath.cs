namespace Shared.Core;

/// <summary>
/// Turns the name of an entry into its parts, or gives the reason the name is refused. An absolute name, a name with a <c>..</c> part and a
/// name that the system does not allow are refused. <c>.</c> parts and empty parts are dropped. In a zip, a backslash separates folders too,
/// since some Windows tools write it that way.
/// </summary>
internal static class ArchivePath
{
    /// <summary>The longest name and the deepest nesting that are accepted, so that a made-up name cannot take much time or memory.</summary>
    private const int MaxLength = 4096;
    private const int MaxDepth = 256;

    /// <summary>The parts of a name, or the reason it is refused. A name with no parts, such as "./", has no refusal and no parts.</summary>
    internal readonly record struct Parsed(IReadOnlyList<string> Parts, string? Refusal);

    /// <param name="name">The name as the archive has it.</param>
    /// <param name="backslashSeparates">Whether a backslash also separates parts, as in a zip.</param>
    internal static Parsed Parse(string name, bool backslashSeparates)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Contains('\0'))
        {
            return Refused("contains a NUL character");
        }

        if (name.Length > MaxLength)
        {
            return Refused("has a name that is too long");
        }

        string text = backslashSeparates ? name.Replace('\\', '/') : name;
        if (IsAbsolute(text))
        {
            return Refused("is an absolute path");
        }

        var parts = new List<string>();
        foreach (string part in text.Split('/'))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                return Refused("has a '..' part, so it would leave the folder");
            }

            if (FileOperations.CheckName(part) is not null)
            {
                return Refused("has a name that this system does not allow");
            }

            parts.Add(part);
        }

        if (parts.Count > MaxDepth)
        {
            return Refused("is in too many nested folders");
        }

        return new Parsed(parts, null);
    }

    /// <summary>The key of a name, with '/' between its parts, or null when the name has no usable path.</summary>
    /// <param name="name">The name as the archive has it, or null.</param>
    /// <param name="backslashSeparates">Whether a backslash also separates parts, as in a zip.</param>
    internal static string? KeyOf(string? name, bool backslashSeparates)
    {
        if (name is null)
        {
            return null;
        }

        Parsed parsed = Parse(name, backslashSeparates);
        return parsed.Refusal is not null || parsed.Parts.Count == 0 ? null : string.Join('/', parsed.Parts);
    }

    /// <summary>
    /// Whether a link's target stays inside the extracted tree. A target may begin with as many <c>..</c> parts as the link's folder is
    /// deep inside that tree, and no <c>..</c> may follow another part, so that a chain of links cannot climb out.
    /// </summary>
    /// <param name="target">The target text as the link has it.</param>
    /// <param name="backslashSeparates">Whether a backslash also separates parts, as in a zip.</param>
    /// <param name="depth">How many folders the link is below the top of the extracted tree.</param>
    /// <returns>Null when the target is allowed, otherwise the reason, which completes "because it ...".</returns>
    internal static string? LinkTargetProblem(string target, bool backslashSeparates, int depth)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Length == 0)
        {
            return "has no target";
        }

        if (target.Contains('\0'))
        {
            return "has a target with a NUL character";
        }

        // Windows itself reads a backslash in a target as a separator, whatever the archive meant.
        string text = backslashSeparates ? target.Replace('\\', '/') : target;
        if (IsAbsolute(text))
        {
            return "points to an absolute path";
        }

        int up = 0;
        bool seenNormal = false;
        foreach (string part in text.Split('/'))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part != "..")
            {
                seenNormal = true;
            }
            else if (seenNormal)
            {
                return "points to '..' after another part";
            }
            else
            {
                up++;
            }
        }

        return up > depth ? "points outside the extracted folder" : null;
    }

    private static bool IsAbsolute(string text) =>
        text.StartsWith('/') || (text.Length >= 2 && text[1] == ':' && char.IsAsciiLetter(text[0]));

    private static Parsed Refused(string reason) => new(Array.Empty<string>(), reason);
}
