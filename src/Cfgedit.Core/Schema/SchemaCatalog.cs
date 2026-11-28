using System.Globalization;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// A catalog in SchemaStore's format: <c>{ "schemas": [ { "name", "description", "fileMatch": [...], "url" } ] }</c>, with cfgedit's
/// <c>"xmlNamespace"</c> as an addition. Unknown members are ignored. A malformed entry is skipped and says why in <see cref="Warnings"/>.
/// </summary>
public sealed class SchemaCatalog
{
    private SchemaCatalog(Uri uri, IReadOnlyList<CatalogEntry> entries, IReadOnlyList<SchemaWarning> warnings)
    {
        Uri = uri;
        Entries = entries;
        Warnings = warnings;
    }

    /// <summary>The catalog's own URI. A relative entry <c>url</c> is resolved against it.</summary>
    public Uri Uri { get; }

    /// <summary>The well-formed entries, in file order.</summary>
    public IReadOnlyList<CatalogEntry> Entries { get; }

    /// <summary>The entries that were skipped, and why. Each is a <see cref="SchemaWarning"/> at the entry's position.</summary>
    public IReadOnlyList<SchemaWarning> Warnings { get; }

    /// <summary>Reads a parsed catalog document. Never throws for the document's content: a malformed catalog is a list of warnings.</summary>
    /// <param name="document">The catalog document, as the resolver loaded it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static SchemaCatalog Parse(SchemaDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var entries = new List<CatalogEntry>();
        var warnings = new List<SchemaWarning>();
        Instance root = document.Root;
        if (root.Kind != InstanceKind.Object)
        {
            warnings.Add(Warning(document, "", root, "the catalog must be a JSON object"));
            return new SchemaCatalog(document.Uri, entries, warnings);
        }

        if (!root.TryGetMember("schemas", out Instance? schemas))
        {
            return new SchemaCatalog(document.Uri, entries, warnings);
        }

        if (schemas.Kind != InstanceKind.Array)
        {
            warnings.Add(Warning(document, "/schemas", schemas, "schemas must be an array"));
            return new SchemaCatalog(document.Uri, entries, warnings);
        }

        for (int index = 0; index < schemas.Items.Count; index++)
        {
            Instance item = schemas.Items[index];
            string pointer = "/schemas/" + index.ToString(CultureInfo.InvariantCulture);
            string? problem = ReadEntry(document, item, out CatalogEntry? entry);
            if (problem is null && entry is not null)
            {
                entries.Add(entry);
            }
            else
            {
                warnings.Add(Warning(document, pointer, item, $"schemas[{index}] is skipped: {problem}"));
            }
        }

        return new SchemaCatalog(document.Uri, entries, warnings);
    }

    /// <summary>
    /// The first entry that applies to a file: one of its <c>fileMatch</c> patterns matches the path, and no pattern prefixed with <c>!</c> does; or,
    /// for an XML file, its <c>xmlNamespace</c> is the root element's namespace. Separators of the path and the patterns are normalised to <c>/</c>.
    /// Names compare as <see cref="PathComparison"/> compares them.
    /// </summary>
    /// <param name="documentPath">The file's path.</param>
    /// <param name="rootNamespace">The namespace of an XML file's root element (the empty string for none), or null for any other file.</param>
    /// <returns>The entry, or null when none applies.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documentPath"/> is null.</exception>
    public CatalogEntry? Match(string documentPath, string? rootNamespace = null)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        string path = documentPath.Replace('\\', '/');
        foreach (CatalogEntry entry in Entries)
        {
            if (entry.Applies(path) || (rootNamespace is not null && entry.XmlNamespace == rootNamespace))
            {
                return entry;
            }
        }

        return null;
    }

    // Null when the entry is well formed, else why it is not. The entry is set only when the problem is null.
    private static string? ReadEntry(SchemaDocument document, Instance item, out CatalogEntry? entry)
    {
        entry = null;
        if (item.Kind != InstanceKind.Object)
        {
            return "it must be an object";
        }

        if (ReadString(item, "name") is not { } name)
        {
            return "name must be a non-empty string";
        }

        string? description = null;
        if (item.TryGetMember("description", out Instance? descriptionValue))
        {
            if (descriptionValue.Kind != InstanceKind.String)
            {
                return "description must be a string";
            }

            description = descriptionValue.String;
        }

        if (!item.TryGetMember("fileMatch", out Instance? fileMatch) || fileMatch.Kind != InstanceKind.Array || fileMatch.Items.Count == 0)
        {
            return "fileMatch must be an array of patterns";
        }

        var patterns = new List<string>();
        foreach (Instance pattern in fileMatch.Items)
        {
            if (pattern.Kind != InstanceKind.String || string.IsNullOrEmpty(pattern.String) || pattern.String == "!")
            {
                return "each fileMatch pattern must be a non-empty string";
            }

            patterns.Add(pattern.String);
        }

        if (ReadString(item, "url") is not { } url)
        {
            return "url must be a non-empty string";
        }

        Uri resolved;
        try
        {
            resolved = new Uri(document.Uri, url);
        }
        catch (UriFormatException)
        {
            return $"url '{url}' is not a valid URI";
        }

        string? xmlNamespace = null;
        if (item.TryGetMember("xmlNamespace", out Instance? xmlNamespaceValue))
        {
            if (xmlNamespaceValue.Kind != InstanceKind.String)
            {
                return "xmlNamespace must be a string";
            }

            xmlNamespace = xmlNamespaceValue.String;
        }

        entry = new CatalogEntry(name, description, patterns, resolved, xmlNamespace);
        return null;
    }

    private static string? ReadString(Instance item, string member) =>
        item.TryGetMember(member, out Instance? value) && value.Kind == InstanceKind.String && !string.IsNullOrEmpty(value.String) ? value.String : null;

    private static SchemaWarning Warning(SchemaDocument document, string pointer, Instance at, string message)
    {
        (int line, int column) = document.PositionOf(at.Start);
        return new SchemaWarning(new Uri(document.Uri.AbsoluteUri + "#" + pointer, UriKind.Absolute), line, column, message);
    }
}

/// <summary>One entry of a catalog: the schema that applies to the files its patterns match.</summary>
/// <param name="Name">The schema's name, shown in the title.</param>
/// <param name="Description">The description, or null.</param>
/// <param name="FileMatch">The patterns. A pattern prefixed with <c>!</c> excludes the files it matches.</param>
/// <param name="Url">The schema's URI, resolved against the catalog's URI.</param>
/// <param name="XmlNamespace">The namespace of the XML files this schema applies to (cfgedit's addition), or null.</param>
public sealed record CatalogEntry(string Name, string? Description, IReadOnlyList<string> FileMatch, Uri Url, string? XmlNamespace)
{
    // A file matches when a positive pattern matches it and no exclusion does. The path is already normalised to '/'.
    internal bool Applies(string path)
    {
        bool included = false;
        foreach (string pattern in FileMatch)
        {
            if (pattern.StartsWith('!'))
            {
                if (CatalogGlob.Matches(pattern[1..], path))
                {
                    return false;
                }
            }
            else if (CatalogGlob.Matches(pattern, path))
            {
                included = true;
            }
        }

        return included;
    }
}

/// <summary>
/// The <c>fileMatch</c> glob of VS Code and SchemaStore. A pattern with no <c>/</c> matches the file name; one with a <c>/</c> matches the end of
/// the path, from the root or from any folder boundary, and one that starts with <c>/</c> matches the whole path. <c>*</c> is any run of characters
/// except <c>/</c>, <c>**</c> is any run, and <c>?</c> is one character. Separators in the pattern and the path are <c>/</c> (a <c>\</c> is read as
/// one). The match is a simulation of the pattern's states over the path's characters, so no input makes it slow.
/// </summary>
internal static class CatalogGlob
{
    private enum Kind
    {
        Literal,
        AnyOne,
        Star,
        DoubleStar,

        // "**/" is zero or more "name/" segments. It occupies two states: the boundary (this token), where the rest of the pattern may start and
        // a separator leads back to, and the middle of a segment (the next token, SegmentRest), where a name's characters are read.
        DoubleStarSlash,
        SegmentRest,
    }

    private readonly record struct Token(Kind Kind, string Text);

    /// <summary>Whether the pattern matches the path, with the file system's case rule.</summary>
    /// <param name="pattern">The glob, without a leading <c>!</c>.</param>
    /// <param name="path">The path. Any <c>\</c> is read as <c>/</c>.</param>
    public static bool Matches(string pattern, string path)
    {
        string normalizedPattern = pattern.Replace('\\', '/');
        string normalizedPath = path.Replace('\\', '/');
        List<Token> tokens = Tokenize(normalizedPattern);
        List<string> characters = CodePoints(normalizedPath);
        StringComparer comparer = PathComparison.Comparer;

        if (!normalizedPattern.Contains('/'))
        {
            // A name: only the file name, the characters after the last separator, can match.
            int last = characters.LastIndexOf("/");
            return Run(tokens, characters, last + 1, comparer);
        }

        if (normalizedPattern.StartsWith('/'))
        {
            return Run(tokens, characters, 0, comparer);
        }

        // Otherwise the pattern may start at the root or after any separator.
        for (int start = 0; start <= characters.Count; start++)
        {
            if ((start == 0 || characters[start - 1] == "/") && Run(tokens, characters, start, comparer))
            {
                return true;
            }
        }

        return false;
    }

    private static List<Token> Tokenize(string pattern)
    {
        var tokens = new List<Token>();
        List<string> points = CodePoints(pattern);
        for (int index = 0; index < points.Count; index++)
        {
            string point = points[index];
            if (point == "*")
            {
                int run = 1;
                while (index + 1 < points.Count && points[index + 1] == "*")
                {
                    run++;
                    index++;
                }

                if (run == 1)
                {
                    tokens.Add(new Token(Kind.Star, point));
                }
                else if (index + 1 < points.Count && points[index + 1] == "/")
                {
                    index++;
                    tokens.Add(new Token(Kind.DoubleStarSlash, "**/"));
                    tokens.Add(new Token(Kind.SegmentRest, string.Empty));
                }
                else
                {
                    tokens.Add(new Token(Kind.DoubleStar, point));
                }
            }
            else if (point == "?")
            {
                tokens.Add(new Token(Kind.AnyOne, point));
            }
            else
            {
                tokens.Add(new Token(Kind.Literal, point));
            }
        }

        return tokens;
    }

    // Splits text into code points, so that a surrogate pair is one character for ? and for the separator test.
    private static List<string> CodePoints(string text)
    {
        var points = new List<string>(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            int length = char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) ? 2 : 1;
            points.Add(text.Substring(index, length));
            index += length - 1;
        }

        return points;
    }

    // Whether the pattern matches characters[start..] entirely. States are the token positions 0..Count; state n is the end of the pattern.
    private static bool Run(List<Token> tokens, List<string> characters, int start, StringComparer comparer)
    {
        int count = tokens.Count;
        bool[] current = new bool[count + 1];
        current[0] = true;
        Close(tokens, current);
        for (int index = start; index < characters.Count; index++)
        {
            string character = characters[index];
            var next = new bool[count + 1];
            for (int state = 0; state < count; state++)
            {
                if (!current[state])
                {
                    continue;
                }

                Token token = tokens[state];
                switch (token.Kind)
                {
                    case Kind.Literal:
                        if (comparer.Equals(character, token.Text))
                        {
                            next[state + 1] = true;
                        }

                        break;
                    case Kind.AnyOne:
                        next[state + 1] = true;
                        break;
                    case Kind.Star:
                        if (character != "/")
                        {
                            next[state] = true;
                        }

                        break;
                    case Kind.DoubleStar:
                        next[state] = true;
                        break;
                    case Kind.DoubleStarSlash:
                        // A name's character starts a segment; a separator is a boundary again.
                        if (character == "/")
                        {
                            next[state] = true;
                        }
                        else
                        {
                            next[state + 1] = true;
                        }

                        break;
                    case Kind.SegmentRest:
                        // Inside a segment: a name's character stays, a separator returns to the boundary before it.
                        if (character == "/")
                        {
                            next[state - 1] = true;
                        }
                        else
                        {
                            next[state] = true;
                        }

                        break;
                }
            }

            Close(tokens, next);
            current = next;
            if (Array.IndexOf(current, true) < 0)
            {
                return false;
            }
        }

        return current[count];
    }

    // A star may match nothing, so its state leads to the next one without consuming a character. A "**/" may match no segment at all, so its
    // boundary leads past its SegmentRest token.
    private static void Close(List<Token> tokens, bool[] states)
    {
        for (int state = 0; state < tokens.Count; state++)
        {
            if (!states[state])
            {
                continue;
            }

            switch (tokens[state].Kind)
            {
                case Kind.Star:
                case Kind.DoubleStar:
                    states[state + 1] = true;
                    break;
                case Kind.DoubleStarSlash:
                    states[state + 2] = true;
                    break;
            }
        }
    }
}
