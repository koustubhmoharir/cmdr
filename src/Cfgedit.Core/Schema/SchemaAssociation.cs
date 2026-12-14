using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>Where a file's schema came from.</summary>
public enum SchemaOrigin
{
    /// <summary>No schema: none is named, or the user picked "None", or the options say no schema.</summary>
    None,

    /// <summary>The schema given in the schema options (see <see cref="SchemaOptions.Schema"/>).</summary>
    CommandLine,

    /// <summary>The user's pick for the file in the settings.</summary>
    UserPick,

    /// <summary>A <c>$schema</c> reference in the file.</summary>
    File,

    /// <summary>An entry of a catalog in the settings.</summary>
    Catalog,

    /// <summary>The schema of the application hosting the editor (see <see cref="SchemaOptions.HostSchema"/>). It is forced: no other rule applies.</summary>
    Host,
}

/// <summary>
/// The schema options: a schema reference and a no-schema flag, which are mutually exclusive; and, when an application hosts the editor, its
/// schema, which is forced.
/// </summary>
/// <param name="Schema">The schema reference given in the options, or null.</param>
/// <param name="NoSchema">Whether the options say that the file has no schema.</param>
/// <param name="HostSchema">
/// The schema of the hosting application, or null. When set, it is the schema of every file, whatever the file names, and the other rules are not
/// consulted. The file's own <c>$schema</c> is then checked against it by the session (a warning, not a schema change).
/// </param>
/// <param name="HostName">The hosting application's name, for messages and the title, or null.</param>
public sealed record SchemaOptions(string? Schema = null, bool NoSchema = false, Uri? HostSchema = null, string? HostName = null);

/// <summary>The schema a file uses, and where it came from.</summary>
/// <param name="Uri">The schema's absolute URI, or null when the file has no schema.</param>
/// <param name="Origin">Which rule gave the schema.</param>
/// <param name="Name">
/// The name shown in the title: the catalog entry's name, else the last path segment of the URI without <c>.schema.json</c> or <c>.json</c>. Null
/// when there is no schema.
/// </param>
/// <param name="Problem">
/// What went wrong on the way: a reference that cannot be turned into a URI, or a catalog that did not load. The choice then fell through to the next
/// rule, and the problem is kept. Null when nothing went wrong.
/// </param>
/// <param name="Locations">
/// For an XML document: every XSD location with the namespace the document asks for (the empty string for none), in order, and <see cref="Uri"/> is the
/// first of them. Those locations make one XSD set. Null for a JSON Schema, and for a choice with no schema.
/// </param>
public sealed record SchemaChoice(
    Uri? Uri,
    SchemaOrigin Origin,
    string? Name,
    string? Problem,
    IReadOnlyList<(string? Namespace, Uri Location)>? Locations = null);

/// <summary>Finds the schema of a file: the first rule that gives one wins.</summary>
public static class SchemaAssociation
{
    /// <summary>
    /// The rules, in order: a host schema (<see cref="SchemaOptions.HostSchema"/>) gives the host's schema and ends the search; the options' no-schema flag gives None; the options' schema gives that schema; the user's pick for the file gives its
    /// schema (a null pick gives None); a <c>$schema</c> reference in the file gives its schema; the catalogs of the settings are searched in
    /// order, and the first entry for the file gives its schema; otherwise there is none. A reference that cannot be turned into a URI, and a
    /// catalog that fails to load, are problems: the choice falls through past them, and the problems are kept.
    /// </summary>
    /// <param name="documentPath">The file's path.</param>
    /// <param name="document">The parsed document, or null when there is none. Its <c>$schema</c> is the in-file reference.</param>
    /// <param name="options">The schema options.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="loadCatalog">
    /// Loads and parses the catalog at a URI. It throws a <see cref="CfgeditException"/> when the catalog cannot be read (the failure is a problem), and
    /// may return null for a catalog with nothing in it.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static SchemaChoice Choose(
        string documentPath,
        ConfigDocument? document,
        SchemaOptions options,
        CfgeditSettings settings,
        Func<Uri, SchemaCatalog?> loadCatalog)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(loadCatalog);

        // An XML document asks for schemas by namespace: a schema picked, given or found in a catalog is for the root element's namespace.
        bool xml = document?.Format is XmlFormat;
        string? rootNamespace = xml ? SchemaReference.XmlRootNamespace(document!) : null;

        if (options.HostSchema is { } hostSchema)
        {
            return Chosen(hostSchema, SchemaOrigin.Host, null, [], rootNamespace);
        }

        if (options.NoSchema)
        {
            return new SchemaChoice(null, SchemaOrigin.None, null, null);
        }

        var problems = new List<string>();

        if (options.Schema is { } commandLine
            && Try(() => SchemaReferences.ToUriIn(commandLine, WorkingFolder()), problems) is { } fromCommandLine)
        {
            return Chosen(fromCommandLine, SchemaOrigin.CommandLine, null, problems, rootNamespace);
        }

        SchemaPick? pick = settings.PickFor(documentPath);
        if (pick is not null)
        {
            if (pick.Schema is null)
            {
                return new SchemaChoice(null, SchemaOrigin.UserPick, null, Join(problems));
            }

            if (Try(() => SchemaReferences.ToUri(pick.Schema, settings.FilePath ?? documentPath), problems) is { } picked)
            {
                return Chosen(picked, SchemaOrigin.UserPick, null, problems, rootNamespace);
            }
        }

        if (xml)
        {
            // Every location the document names is a schema of the set. A location that cannot be used is a problem and the others still count.
            (IReadOnlyList<XmlLocationReference> references, IReadOnlyList<string> xmlProblems) = SchemaReference.XmlLocations(document!);
            problems.AddRange(xmlProblems);
            var located = new List<(string? Namespace, Uri Location)>();
            foreach (XmlLocationReference reference in references)
            {
                if (Try(() => SchemaReferences.ToUri(reference.Text, documentPath), problems) is { } location)
                {
                    located.Add((reference.Namespace, location));
                }
            }

            if (located.Count > 0)
            {
                return new SchemaChoice(located[0].Location, SchemaOrigin.File, NameOf(located[0].Location), Join(problems), located);
            }
        }
        else
        {
            FoundReference? reference = document is null ? null : SchemaReference.Find(document);
            if (reference is not null
                && Try(() => SchemaReferences.ToUri(reference.Text, documentPath), problems) is { } fromFile)
            {
                return Chosen(fromFile, SchemaOrigin.File, null, problems, null);
            }
        }

        foreach (string catalogReference in settings.Catalogs)
        {
            if (Try(() => SchemaReferences.ToUri(catalogReference, settings.FilePath ?? documentPath), problems) is not { } catalogUri)
            {
                continue;
            }

            SchemaCatalog? catalog;
            try
            {
                catalog = loadCatalog(catalogUri);
            }
            catch (CfgeditException ex)
            {
                problems.Add($"catalog {catalogUri.AbsoluteUri}: {Describe(ex)}");
                continue;
            }

            CatalogEntry? entry = catalog?.Match(documentPath, rootNamespace);
            if (entry is not null)
            {
                return Chosen(entry.Url, SchemaOrigin.Catalog, entry.Name, problems, rootNamespace);
            }
        }

        return new SchemaChoice(null, SchemaOrigin.None, null, Join(problems));
    }

    /// <summary>The name shown for a schema URI: the last path segment without <c>.schema.json</c> or <c>.json</c>.</summary>
    /// <param name="uri">The schema's URI.</param>
    internal static string NameOf(Uri uri)
    {
        string segment = uri.IsAbsoluteUri && uri.Segments.Length > 0 ? Uri.UnescapeDataString(uri.Segments[^1].TrimEnd('/')) : string.Empty;
        if (segment.Length == 0)
        {
            segment = uri.IsAbsoluteUri ? uri.Host : uri.OriginalString;
        }

        // The longest matching suffix first, so "app.schema.json" gives "app", not "app.schema".
        foreach (string suffix in (string[])[".schema.json", ".json", ".xsd"])
        {
            if (segment.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && segment.Length > suffix.Length)
            {
                return segment[..^suffix.Length];
            }
        }

        return segment;
    }

    // A choice of one location. For an XML document, <paramref name="asked"/> is the namespace the document asks for (the root element's), else null.
    private static SchemaChoice Chosen(Uri uri, SchemaOrigin origin, string? name, List<string> problems, string? asked) =>
        new(uri, origin, name ?? NameOf(uri), Join(problems), asked is null ? null : [(asked, uri)]);

    // The URI of a reference, or null with the problem added to the list.
    private static Uri? Try(Func<Uri> convert, List<string> problems)
    {
        try
        {
            return convert();
        }
        catch (CfgeditException ex)
        {
            problems.Add(Describe(ex));
            return null;
        }
    }

    private static string? Join(List<string> problems) => problems.Count == 0 ? null : string.Join("; ", problems);

    private static string WorkingFolder() => Path.GetFullPath(".");

    // The message of an exception with its position, as a problem reads it. Internal: the session words its catalog problems the same way.
    internal static string Describe(CfgeditException ex) =>
        ex.Line is int line ? $"{ex.Message} at {line}:{ex.Column ?? 1}" : ex.Message;
}
