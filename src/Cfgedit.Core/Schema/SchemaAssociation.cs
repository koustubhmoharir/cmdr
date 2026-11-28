using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>Where a file's schema came from.</summary>
public enum SchemaOrigin
{
    /// <summary>No schema: none is named, or the user picked "None" or --no-schema.</summary>
    None,

    /// <summary>The <c>--schema</c> option.</summary>
    CommandLine,

    /// <summary>The user's pick for the file in the settings.</summary>
    UserPick,

    /// <summary>A <c>$schema</c> reference in the file.</summary>
    File,

    /// <summary>An entry of a catalog in the settings.</summary>
    Catalog,
}

/// <summary>The schema options of the command line: <c>--schema</c> and <c>--no-schema</c>, which are mutually exclusive.</summary>
/// <param name="Schema">The reference given to <c>--schema</c>, or null.</param>
/// <param name="NoSchema">Whether <c>--no-schema</c> was given.</param>
public sealed record SchemaOptions(string? Schema = null, bool NoSchema = false);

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
public sealed record SchemaChoice(Uri? Uri, SchemaOrigin Origin, string? Name, string? Problem);

/// <summary>Finds the schema of a file: the first rule that gives one wins.</summary>
public static class SchemaAssociation
{
    /// <summary>
    /// The rules, in order: <c>--no-schema</c> gives None; <c>--schema</c> gives the command line's schema; the user's pick for the file gives its
    /// schema (a null pick gives None); a <c>$schema</c> reference in the file gives its schema; the catalogs of the settings are searched in
    /// order, and the first entry for the file gives its schema; otherwise there is none. A reference that cannot be turned into a URI, and a
    /// catalog that fails to load, are problems: the choice falls through past them, and the problems are kept.
    /// </summary>
    /// <param name="documentPath">The file's path.</param>
    /// <param name="document">The parsed document, or null when there is none. Its <c>$schema</c> is the in-file reference.</param>
    /// <param name="options">The command line's schema options.</param>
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

        if (options.NoSchema)
        {
            return new SchemaChoice(null, SchemaOrigin.None, null, null);
        }

        var problems = new List<string>();

        if (options.Schema is { } commandLine
            && Try(() => SchemaReferences.ToUriIn(commandLine, WorkingFolder()), problems) is { } fromCommandLine)
        {
            return Chosen(fromCommandLine, SchemaOrigin.CommandLine, null, problems);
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
                return Chosen(picked, SchemaOrigin.UserPick, null, problems);
            }
        }

        FoundReference? reference = document is null ? null : SchemaReference.Find(document);
        if (reference is not null
            && Try(() => SchemaReferences.ToUri(reference.Text, documentPath), problems) is { } fromFile)
        {
            return Chosen(fromFile, SchemaOrigin.File, null, problems);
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

            CatalogEntry? entry = catalog?.Match(documentPath);
            if (entry is not null)
            {
                return Chosen(entry.Url, SchemaOrigin.Catalog, entry.Name, problems);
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

        const string Long = ".schema.json";
        const string Short = ".json";
        if (segment.EndsWith(Long, StringComparison.OrdinalIgnoreCase) && segment.Length > Long.Length)
        {
            return segment[..^Long.Length];
        }

        if (segment.EndsWith(Short, StringComparison.OrdinalIgnoreCase) && segment.Length > Short.Length)
        {
            return segment[..^Short.Length];
        }

        return segment;
    }

    private static SchemaChoice Chosen(Uri uri, SchemaOrigin origin, string? name, List<string> problems) =>
        new(uri, origin, name ?? NameOf(uri), Join(problems));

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
