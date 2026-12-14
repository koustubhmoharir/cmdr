using System.Text.RegularExpressions;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>A schema reference that a document names in its own text.</summary>
/// <param name="Text">The reference as written. It is not yet a URI.</param>
/// <param name="Node">The node of the member that holds the reference.</param>
public sealed record FoundReference(string Text, NodePath Node);

/// <summary>An XSD location that an XML document names on its root element, with the namespace it asks for.</summary>
/// <param name="Namespace">The namespace of an <c>xsi:schemaLocation</c> pair; the empty string for <c>xsi:noNamespaceSchemaLocation</c>.</param>
/// <param name="Text">The location as written. It is not yet a URI.</param>
public sealed record XmlLocationReference(string Namespace, string Text);

/// <summary>Finds the schema that a document names in its own text: in YAML and TOML, a comment; in XML, the <c>xsi</c> attributes of the root element; else a top-level <c>$schema</c> key.</summary>
public static class SchemaReference
{
    private const string MemberName = "$schema";

    // The XML Schema instance namespace: the xsi attributes are in it, whatever their prefix.
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    // The XML white space of attribute values, which separates the tokens of xsi:schemaLocation.
    private static readonly char[] XmlSpace = [' ', '\t', '\r', '\n'];

    /// <summary>
    /// The reference of a document. YAML: the first <c>yaml-language-server: $schema=</c> comment in the file, else the top-level <c>$schema</c> string
    /// of the first document. TOML: the first <c>#:schema</c> line before the first key or header, else the top-level <c>$schema</c> string.
    /// XML: the first location of the root element's <c>xsi:schemaLocation</c> or <c>xsi:noNamespaceSchemaLocation</c> (see <see cref="XmlLocations"/>),
    /// on the root element, which is the node of the reference. JSON: the last top-level <c>$schema</c> member whose value is a string. Other formats,
    /// and a JSON document whose root is not an object, have no reference and give null.
    /// </summary>
    /// <param name="document">The parsed document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static FoundReference? Find(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        switch (document.Format)
        {
            case YamlFormat:
                return FindYaml(document);
            case TomlFormat:
                return FindToml(document);
            case XmlFormat:
                return FindXml(document);
            case not JsonFormat:
                return null;
        }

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

    /// <summary>
    /// The edit that makes <paramref name="reference"/> the document's top-level <c>$schema</c>. The last top-level <c>$schema</c> member is set to
    /// the reference, whatever its kind; when there is none, <c>"$schema"</c> is inserted as the root object's first member. Null when the root is
    /// not an object (or the document has no root object), and nothing is to be written.
    /// </summary>
    /// <param name="document">The parsed document.</param>
    /// <param name="reference">The reference text to write, as <see cref="SchemaReferences.ReferenceFor"/> gives it.</param>
    /// <param name="targetNamespace">
    /// XML only: the target namespace of the schema the reference names. Null or empty writes <c>xsi:noNamespaceSchemaLocation</c>; a namespace writes
    /// an <c>xsi:schemaLocation</c> pair for it. Other formats ignore it.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="CfgeditException">
    /// XML: the root element has no root, or the prefix <c>xmlns:xsi</c> is already bound to another namespace, so the attribute cannot be written.
    /// </exception>
    public static EditOp? Write(ConfigDocument document, string reference, string? targetNamespace = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(reference);
        switch (document.Format)
        {
            case YamlFormat:
                return WriteYaml(document, reference);
            case TomlFormat:
                return WriteToml(document, reference);
            case XmlFormat:
                return WriteXml(document, reference, targetNamespace);
            case not JsonFormat:
                return null;
        }

        Instance? root = InstanceView.FromDocument(document);
        if (root is null || root.Kind != InstanceKind.Object || root.Node is not { } rootPath)
        {
            return null;
        }

        InstanceMember? existing = null;
        foreach (InstanceMember member in root.Members)
        {
            if (member.Key == MemberName)
            {
                existing = member;
            }
        }

        if (existing?.Node is { } node)
        {
            return new ChangeJsonType(node, JsonValueKind.String, reference);
        }

        return new InsertNode(rootPath, 0, new NewJsonValue(MemberName, JsonValueKind.String, reference));
    }

    // ----- YAML -----

    // yaml-language-server's modeline: a comment whose text is `yaml-language-server: $schema=<ref>` (after the '#').
    private static readonly Regex YamlModeline = new(@"\A\s*yaml-language-server:\s*\$schema=(\S.*?)\s*\z", RegexOptions.CultureInvariant);

    // Taplo's directive: a comment whose text is `:schema <ref>` (after the '#'), before the first key or header.
    private static readonly Regex TomlDirective = new(@"\A:schema\s+(\S.*?)\s*\z", RegexOptions.CultureInvariant);

    /// <summary>The first modeline in the stream, anywhere in it, and then the top-level <c>$schema</c> string of the first document.</summary>
    private static FoundReference? FindYaml(ConfigDocument document)
    {
        foreach (DocNode node in Walk(document.Root))
        {
            if (node.Kind == NodeKind.YamlComment && Modeline(node, YamlModeline) is { } text)
            {
                return new FoundReference(text, node.Path);
            }
        }

        DocNode? first = FirstYamlValue(document.Root);
        if (first is not { Kind: NodeKind.YamlMapping })
        {
            return null;
        }

        return LastSchemaMember(first);
    }

    /// <summary>The modeline that <see cref="FindYaml"/> finds, as a node, for <see cref="WriteYaml"/> to replace.</summary>
    private static DocNode? YamlModelineNode(ConfigDocument document)
    {
        return Walk(document.Root).FirstOrDefault(node => node.Kind == NodeKind.YamlComment && Modeline(node, YamlModeline) is not null);
    }

    /// <summary>
    /// The modeline is inserted as the first entry of the first document's root collection: the first line of a file that has no directive or
    /// <c>---</c>, and the line after them otherwise. The YAML planner refuses a comment at the document level, so a modeline cannot go before
    /// a directive. A root that is a scalar (or a document with no root) has no collection to hold it, and then nothing is written (null). An
    /// existing modeline's comment has its text replaced where it is.
    /// </summary>
    private static EditOp? WriteYaml(ConfigDocument document, string reference)
    {
        string text = " yaml-language-server: $schema=" + reference;
        if (YamlModelineNode(document) is { } existing)
        {
            return new SetPart(existing.Path, PartKind.Comment, -1, text);
        }

        DocNode? root = FirstYamlValue(document.Root);
        if (root is not { Kind: NodeKind.YamlMapping or NodeKind.YamlSequence })
        {
            return null;
        }

        return new InsertNode(root.Path, 0, new NewYamlComment(text));
    }

    // ----- TOML -----

    /// <summary>The first <c>#:schema</c> line that comes before the first key or header, and then the top-level <c>$schema</c> string.</summary>
    private static FoundReference? FindToml(ConfigDocument document)
    {
        DocNode? directive = TomlDirectiveNode(document);
        if (directive is not null)
        {
            return new FoundReference(Modeline(directive, TomlDirective)!, directive.Path);
        }

        DocNode? table = document.Root.Children.FirstOrDefault(child => child.Kind == NodeKind.TomlTable);
        return table is null ? null : LastSchemaMember(table);
    }

    /// <summary>
    /// The first comment line of the file that is a <c>#:schema</c> line and lies before the first key or header of the document. Only such a line
    /// counts, as Taplo reads it.
    /// </summary>
    private static DocNode? TomlDirectiveNode(ConfigDocument document)
    {
        int firstKey = int.MaxValue;
        foreach (DocNode node in Walk(document.Root))
        {
            if (node.Kind is NodeKind.TomlTable or NodeKind.TomlArray or NodeKind.TomlScalar
                && node.Parts.FirstOrDefault(part => part.Kind == PartKind.Key) is { } key)
            {
                firstKey = Math.Min(firstKey, key.Start);
            }
        }

        foreach (DocNode node in Walk(document.Root))
        {
            if (node.Kind == NodeKind.TomlComment && node.Start < firstKey && Modeline(node, TomlDirective) is not null)
            {
                return node;
            }
        }

        return null;
    }

    private static EditOp WriteToml(ConfigDocument document, string reference)
    {
        string text = ":schema " + reference;
        if (TomlDirectiveNode(document) is { } existing)
        {
            return new SetPart(existing.Path, PartKind.Comment, -1, text);
        }

        DocNode table = document.Root.Children.First(child => child.Kind == NodeKind.TomlTable);
        return new InsertNode(table.Path, 0, new NewTomlComment(text));
    }

    // ----- XML -----

    /// <summary>
    /// The XSD locations that an XML document names on its root element: each <c>xsi:schemaLocation</c> pair in attribute order (namespace, then
    /// location), then the <c>xsi:noNamespaceSchemaLocation</c> value. The <c>xsi</c> prefix is whatever prefix the root element binds to the XSI
    /// namespace. A <c>schemaLocation</c> with an odd number of values gives a problem for its last value; the pairs before it are kept.
    /// </summary>
    /// <param name="document">The parsed XML document.</param>
    /// <returns>The locations, and the problems found with them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static (IReadOnlyList<XmlLocationReference> Locations, IReadOnlyList<string> Problems) XmlLocations(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var locations = new List<XmlLocationReference>();
        var problems = new List<string>();
        if (XmlRootElement(document) is not { } root || XsiPrefix(root) is not { } prefix)
        {
            return (locations, problems);
        }

        if (AttributeValue(root, prefix + ":schemaLocation") is { } pairs)
        {
            string[] tokens = pairs.Split(XmlSpace, StringSplitOptions.RemoveEmptyEntries);
            for (int index = 0; index + 1 < tokens.Length; index += 2)
            {
                locations.Add(new XmlLocationReference(tokens[index], tokens[index + 1]));
            }

            if (tokens.Length % 2 == 1)
            {
                problems.Add($"xsi:schemaLocation has a namespace with no location: '{tokens[^1]}'");
            }
        }

        if (AttributeValue(root, prefix + ":noNamespaceSchemaLocation") is { } location && location.Trim(XmlSpace) is { Length: > 0 } text)
        {
            locations.Add(new XmlLocationReference(string.Empty, text));
        }

        return (locations, problems);
    }

    /// <summary>
    /// The namespace of an XML document's root element: the value of the <c>xmlns</c> (or <c>xmlns:prefix</c>) attribute that the root element's name
    /// uses, or the empty string when there is none (no namespace).
    /// </summary>
    /// <param name="document">The parsed XML document.</param>
    internal static string XmlRootNamespace(ConfigDocument document)
    {
        if (XmlRootElement(document) is not { } root)
        {
            return string.Empty;
        }

        string name = root.Parts.First(part => part.Kind == PartKind.ElementName).Value;
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        string attribute = colon < 0 ? "xmlns" : "xmlns:" + name[..colon];
        return AttributeValue(root, attribute) ?? string.Empty;
    }

    private static FoundReference? FindXml(ConfigDocument document)
    {
        if (XmlRootElement(document) is not { } root || XmlLocations(document).Locations is not [{ } first, ..])
        {
            return null;
        }

        return new FoundReference(first.Text, root.Path);
    }

    /// <summary>
    /// The edit that writes the reference on the root element, in the form its namespace asks for. A schema with no namespace is written as
    /// <c>xsi:noNamespaceSchemaLocation</c>; a schema with a namespace as an <c>xsi:schemaLocation</c> pair. The <c>xsi</c> prefix the root element
    /// binds is reused; when none is bound, <c>xmlns:xsi</c> is appended as well. An attribute that is already there has its value replaced: the
    /// location after the namespace's pair in <c>schemaLocation</c>, else the pair is appended to the value. Other attributes are not touched, and the
    /// attribute is added after the existing ones.
    /// </summary>
    private static EditOp WriteXml(ConfigDocument document, string reference, string? targetNamespace)
    {
        DocNode root = XmlRootElement(document) ?? throw new CfgeditException("the document has no root element");
        bool noNamespace = string.IsNullOrEmpty(targetNamespace);
        string local = noNamespace ? "noNamespaceSchemaLocation" : "schemaLocation";
        int count = root.Parts.Count(part => part.Kind == PartKind.AttributeName);
        if (XsiPrefix(root) is not { } prefix)
        {
            if (AttributeValue(root, "xmlns:xsi") is not null)
            {
                throw new CfgeditException("the prefix xsi is bound to another namespace, so the schema reference cannot be written");
            }

            string added = noNamespace ? reference : targetNamespace + " " + reference;
            return new CompositeEdit(
            [
                new InsertAttribute(root.Path, count, "xmlns:xsi", XsiNamespace),
                new InsertAttribute(root.Path, count + 1, "xsi:" + local, added),
            ]);
        }

        string name = prefix + ":" + local;
        if (AttributeIndex(root, name) is { } index)
        {
            string current = AttributeValue(root, name) ?? string.Empty;
            string updated = noNamespace ? reference : ReplacePair(current, targetNamespace!, reference);
            return new SetPart(root.Path, PartKind.AttributeValue, index, updated);
        }

        string value = noNamespace ? reference : targetNamespace + " " + reference;
        return new InsertAttribute(root.Path, count, name, value);
    }

    // The value with the location of the namespace's pair replaced, or with the pair appended when the value has no pair for that namespace. The
    // rest of the value is kept as it is.
    private static string ReplacePair(string value, string targetNamespace, string reference)
    {
        var tokens = new List<(int Start, int Length, string Text)>();
        int start = -1;
        for (int index = 0; index <= value.Length; index++)
        {
            bool space = index == value.Length || value[index] is ' ' or '\t' or '\r' or '\n';
            if (space && start >= 0)
            {
                tokens.Add((start, index - start, value[start..index]));
                start = -1;
            }
            else if (!space && start < 0)
            {
                start = index;
            }
        }

        for (int index = 0; index + 1 < tokens.Count; index += 2)
        {
            if (tokens[index].Text == targetNamespace)
            {
                (int locationStart, int locationLength, _) = tokens[index + 1];
                return value[..locationStart] + reference + value[(locationStart + locationLength)..];
            }
        }

        string separator = value.Length == 0 || char.IsWhiteSpace(value[^1]) ? string.Empty : " ";
        return value + separator + targetNamespace + " " + reference;
    }

    // The root element: the document's only element child (the prolog and epilog hold comments and processing instructions only).
    private static DocNode? XmlRootElement(ConfigDocument document) =>
        document.Root.Children.FirstOrDefault(child => child.Kind == NodeKind.XmlElement);

    // The prefix the root element binds to the XSI namespace, or null when none does.
    private static string? XsiPrefix(DocNode root)
    {
        const string Declaration = "xmlns:";
        foreach (DocPart part in root.Parts)
        {
            if (part.Kind == PartKind.AttributeName
                && part.Value.StartsWith(Declaration, StringComparison.Ordinal)
                && AttributeValue(root, part.Value) == XsiNamespace)
            {
                return part.Value[Declaration.Length..];
            }
        }

        return null;
    }

    // The index of the attribute with a name (qualified, as written), or null when the element has no such attribute.
    private static int? AttributeIndex(DocNode element, string name)
    {
        foreach (DocPart part in element.Parts)
        {
            if (part.Kind == PartKind.AttributeName && part.Value == name)
            {
                return part.AttributeIndex;
            }
        }

        return null;
    }

    // The decoded value of the attribute with a name, or null when the element has no such attribute.
    private static string? AttributeValue(DocNode element, string name)
    {
        if (AttributeIndex(element, name) is not { } index)
        {
            return null;
        }

        return element.Parts.FirstOrDefault(part => part.Kind == PartKind.AttributeValue && part.AttributeIndex == index)?.Value ?? string.Empty;
    }

    // ----- Shared helpers -----

    /// <summary>The reference of a comment whose text matches the pattern, or null.</summary>
    private static string? Modeline(DocNode comment, Regex pattern)
    {
        string content = InstanceView.PartOf(comment, PartKind.Comment).Value;
        Match match = pattern.Match(content);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>The first row of a stream that is a value: the root of a single document, or the first document's root.</summary>
    private static DocNode? FirstYamlValue(DocNode tree)
    {
        foreach (DocNode child in tree.Children)
        {
            if (child.Kind == NodeKind.YamlDocument)
            {
                return child.Children.FirstOrDefault(IsYamlValue);
            }

            if (IsYamlValue(child))
            {
                return child;
            }
        }

        return null;
    }

    private static bool IsYamlValue(DocNode node)
    {
        return node.Kind is NodeKind.YamlMapping or NodeKind.YamlSequence or NodeKind.YamlScalar or NodeKind.YamlAlias;
    }

    /// <summary>
    /// The last member of a mapping or table node named <c>$schema</c> whose value is a string (a YAML or TOML scalar of the string kind). Only
    /// the node's own members count, not the members that a merge key brings in: a merge key is not a member of the tree.
    /// </summary>
    private static FoundReference? LastSchemaMember(DocNode table)
    {
        FoundReference? found = null;
        foreach (DocNode child in table.Children)
        {
            if (child.Kind is not (NodeKind.YamlScalar or NodeKind.TomlScalar))
            {
                continue;
            }

            DocPart? key = child.Parts.FirstOrDefault(part => part.Kind == PartKind.Key);
            bool isString = child.YamlKind == YamlValueKind.String || child.TomlKind == TomlValueKind.String;
            if (key?.Value == MemberName && isString)
            {
                found = new FoundReference(InstanceView.PartOf(child, PartKind.Value).Value, child.Path);
            }
        }

        return found;
    }

    /// <summary>The node and every node below it, in document order.</summary>
    private static IEnumerable<DocNode> Walk(DocNode node)
    {
        yield return node;
        foreach (DocNode child in node.Children)
        {
            foreach (DocNode descendant in Walk(child))
            {
                yield return descendant;
            }
        }
    }
}

/// <summary>Turns a schema reference (as written in a file, in the settings or in the schema options) into a URI.</summary>
public static class SchemaReferences
{
    /// <summary>
    /// The text a document names its schema by, for a reference as cfgedit stores it. A file is written as its path relative to the document's
    /// folder, with forward slashes (a file in the same folder is just its name). Anything else is written as its absolute URI.
    /// </summary>
    /// <param name="reference">The reference: a path or a URI.</param>
    /// <param name="documentPath">The path of the document the reference is written into.</param>
    /// <exception cref="CfgeditException">The reference is not a usable URI or path (see <see cref="ToUri"/>).</exception>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static string ReferenceFor(string reference, string documentPath)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(documentPath);
        Uri uri = ToUri(reference, documentPath);
        if (!uri.IsFile)
        {
            return uri.AbsoluteUri;
        }

        string folder = FolderOf(documentPath);
        return Path.GetRelativePath(folder, uri.LocalPath).Replace('\\', '/');
    }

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
