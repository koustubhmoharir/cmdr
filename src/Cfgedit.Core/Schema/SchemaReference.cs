using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>A schema reference that a document names in its own text.</summary>
/// <param name="Text">The reference as written. It is not yet a URI.</param>
/// <param name="Node">The node of the member that holds the reference.</param>
public sealed record FoundReference(string Text, NodePath Node);

/// <summary>Finds the schema that a document names in its own text. Only the JSON family has one so far (S4 and S5 add the others).</summary>
public static class SchemaReference
{
    private const string MemberName = "$schema";

    /// <summary>
    /// The last top-level <c>$schema</c> member whose value is a string. Other formats, and a JSON document whose root is not an object, have no
    /// reference and give null.
    /// </summary>
    /// <param name="document">The parsed document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static FoundReference? Find(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Instance? root = InstanceView.FromDocument(document);
        if (root is null || root.Kind != InstanceKind.Object)
        {
            return null;
        }

        FoundReference? found = null;
        foreach (InstanceMember member in root.Members)
        {
            if (member.Key == MemberName && member.Value.Kind == InstanceKind.String && member.Value.String is { } text)
            {
                found = new FoundReference(text, member.Node ?? NodePath.Empty);
            }
        }

        return found;
    }
}

/// <summary>Turns a schema reference (as written in a file, in the settings or on the command line) into a URI.</summary>
public static class SchemaReferences
{
    /// <summary>
    /// A reference is a URI when it has a scheme of two or more letters (<c>file:</c>, <c>http:</c>, <c>urn:</c>…): it is kept as written. A Windows
    /// path (<c>C:\x\s.json</c>, <c>\\server\share\s.json</c>) is a path, not a URI with the scheme <c>c</c>. Any other reference is a path: an
    /// absolute one as it is, a relative one resolved against the folder of <paramref name="documentPath"/>, and turned into a <c>file:</c> URI.
    /// A Windows path is converted only on Windows; elsewhere it is a problem.
    /// </summary>
    /// <param name="reference">The reference: a path or an absolute URI.</param>
    /// <param name="documentPath">The path of the document the reference is relative to. Its folder is the base of a relative path.</param>
    /// <returns>The absolute URI.</returns>
    /// <exception cref="CfgeditException">
    /// The reference is empty, a URI that does not parse (an <c>http</c> or <c>https</c> URI with no host, or invalid characters), a path that
    /// cannot be used, or a Windows path on a system other than Windows. The message names the reference.
    /// </exception>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Uri ToUri(string reference, string documentPath)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(documentPath);
        return ToUriIn(reference, FolderOf(documentPath));
    }

    /// <summary>As <see cref="ToUri"/>, with the folder that a relative path is resolved against instead of a document's.</summary>
    /// <param name="reference">The reference.</param>
    /// <param name="folder">An absolute folder.</param>
    internal static Uri ToUriIn(string reference, string folder)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new CfgeditException("the schema reference is empty");
        }

        if (IsWindowsPath(reference))
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new CfgeditException($"'{reference}' is a Windows path, which cannot be used on this system");
            }

            return FileUri(reference, folder);
        }

        if (HasScheme(reference))
        {
            if (!Uri.TryCreate(reference, UriKind.Absolute, out Uri? uri))
            {
                throw new CfgeditException($"'{reference}' is not a valid URI");
            }

            if (uri.Scheme is "http" or "https" && uri.Host.Length == 0)
            {
                throw new CfgeditException($"'{reference}' has no host");
            }

            return uri;
        }

        return FileUri(reference, folder);
    }

    /// <summary>The folder of a document path, as an absolute path.</summary>
    private static string FolderOf(string documentPath)
    {
        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(documentPath)) ?? Path.GetFullPath(documentPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new CfgeditException($"'{documentPath}' is not a valid path", ex);
        }
    }

    private static Uri FileUri(string reference, string folder)
    {
        try
        {
            return new Uri(Path.GetFullPath(reference, folder), UriKind.Absolute);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException)
        {
            throw new CfgeditException($"'{reference}' is not a valid path", ex);
        }
    }

    // A drive letter (C:) or a UNC prefix (\\server). A single letter before the colon is a drive, so it is not a scheme.
    private static bool IsWindowsPath(string reference) =>
        (reference.Length >= 2 && char.IsAsciiLetter(reference[0]) && reference[1] == ':')
        || reference.StartsWith(@"\\", StringComparison.Ordinal);

    // A scheme: a letter, then letters, digits, plus, minus or dots, then a colon. Two letters at least, so that a drive letter is not one.
    private static bool HasScheme(string reference)
    {
        if (reference.Length == 0 || !char.IsAsciiLetter(reference[0]))
        {
            return false;
        }

        int index = 1;
        while (index < reference.Length && (char.IsAsciiLetterOrDigit(reference[index]) || reference[index] is '+' or '-' or '.'))
        {
            index++;
        }

        return index >= 2 && index < reference.Length && reference[index] == ':';
    }
}
