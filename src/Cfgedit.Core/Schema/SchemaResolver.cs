using System.Text;
using Cfgedit.Core.Model;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Turns a schema URI into a parsed <see cref="SchemaDocument"/>. The sources are asked in order, and the first one that has the
/// document gives its text. A document is identified by its absolute URI without the fragment, so <c>…/schema#</c> and
/// <c>…/schema</c> are one document. Each document is loaded once per resolver: a second <see cref="Load"/> returns the same
/// instance and asks no source again. Failures are <see cref="CfgeditException"/>s with the document's URI as
/// <see cref="CfgeditException.Path"/>. The resolver is not thread-safe, as cfgedit is single-threaded.
/// </summary>
public sealed class SchemaResolver
{
    /// <summary>The largest document, in bytes (UTF-16 characters times two for text from a non-file source).</summary>
    public const int MaxDocumentBytes = 10 * 1024 * 1024;

    /// <summary>The most documents one resolver loads.</summary>
    public const int MaxDocuments = 200;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")
        ?? throw new InvalidOperationException("The JSONC format is not registered.");

    private readonly ISchemaSource[] _sources;
    private readonly int _maxDocuments;
    private readonly int _maxDocumentBytes;
    private readonly Dictionary<Uri, string> _texts = [];
    private readonly Dictionary<Uri, SchemaDocument> _loaded = [];
    private readonly List<Uri> _missingRemote = [];

    /// <summary>
    /// The http and https documents that were asked for and that no source has, in the order first asked. A remote document is recorded whether it
    /// is asked for at load, for an XSD's text, or during lazy compilation, so the caller can offer to fetch it. A file that is missing is not here.
    /// </summary>
    public IReadOnlyList<Uri> MissingRemote => _missingRemote.AsReadOnly();

    /// <summary>Creates the resolver.</summary>
    /// <param name="sources">The sources, asked in this order. The list is copied.</param>
    /// <param name="maxDocuments">The most documents this resolver loads.</param>
    /// <param name="maxDocumentBytes">The largest document, in bytes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="sources"/> has a null element.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit is not positive.</exception>
    public SchemaResolver(IReadOnlyList<ISchemaSource> sources, int maxDocuments = MaxDocuments, int maxDocumentBytes = MaxDocumentBytes)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDocuments);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDocumentBytes);
        if (sources.Any(source => source is null))
        {
            throw new ArgumentException("A schema source is null.", nameof(sources));
        }

        _sources = [.. sources];
        _maxDocuments = maxDocuments;
        _maxDocumentBytes = maxDocumentBytes;
    }

    /// <summary>Loads the schema document at <paramref name="uri"/>, or returns the one already loaded.</summary>
    /// <param name="uri">The absolute URI of the document. A fragment is ignored.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="CfgeditException">
    /// No source has the document, it is larger than the limit, the resolver already holds the most documents, or its text does
    /// not parse as JSONC (<see cref="CfgeditException.Line"/> and <see cref="CfgeditException.Column"/> say where). A failure
    /// from a source is passed on unchanged.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public SchemaDocument Load(Uri uri) =>
        Find(uri) ?? throw new CfgeditException($"schema not found: {SchemaUris.DocumentKey(uri).AbsoluteUri}")
        {
            Path = SchemaUris.DocumentKey(uri).AbsoluteUri,
        };

    /// <summary>
    /// Like <see cref="Load"/>, but a document that no source has is null rather than an error. Used for a <c>$schema</c> that names
    /// a meta-schema this build does not have: the schema then takes the dialect it would have without one.
    /// </summary>
    /// <exception cref="CfgeditException">The document is too large, too many, or does not parse.</exception>
    internal SchemaDocument? TryLoad(Uri uri) => Find(uri);

    /// <summary>
    /// Gives the raw text of the schema document at <paramref name="uri"/>, without parsing it as JSON. It is used for the XML schema documents
    /// (XSD), which <see cref="XsdSchemaSet"/> parses itself. The sources, the size and count limits and the caching are those of
    /// <see cref="Load"/>: a second call returns the same text and asks no source again.
    /// </summary>
    /// <param name="uri">The absolute URI of the document. A fragment is ignored.</param>
    /// <returns>The document's key (its URI without the fragment) and its text.</returns>
    /// <exception cref="CfgeditException">No source has the document, it is larger than the limit, or the resolver already holds the most documents.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public (Uri Uri, string Text) LoadText(Uri uri)
    {
        Uri key = SchemaUris.DocumentKey(uri);
        return FindText(key) is { } text
            ? (key, text)
            : throw new CfgeditException($"schema not found: {key.AbsoluteUri}") { Path = key.AbsoluteUri };
    }

    /// <summary>Like <see cref="LoadText"/>, but a document that no source has is null rather than an error.</summary>
    /// <exception cref="CfgeditException">The document is too large or there are too many documents.</exception>
    internal (Uri Uri, string Text)? TryLoadText(Uri uri)
    {
        Uri key = SchemaUris.DocumentKey(uri);
        return FindText(key) is { } text ? (key, text) : null;
    }

    private SchemaDocument? Find(Uri uri)
    {
        Uri key = SchemaUris.DocumentKey(uri);
        if (_loaded.TryGetValue(key, out SchemaDocument? document))
        {
            return document;
        }

        if (FindText(key) is not { } text)
        {
            return null;
        }

        document = Parse(key, text);
        _loaded.Add(key, document);
        return document;
    }

    // The text of a document key, from the cache or from the first source that has it. Null when no source has it.
    private string? FindText(Uri key)
    {
        if (_texts.TryGetValue(key, out string? cached))
        {
            return cached;
        }

        string? text = null;
        ISchemaSource? owner = null;
        foreach (ISchemaSource source in _sources)
        {
            text = source.Load(key);
            if (text is not null)
            {
                owner = source;
                break;
            }
        }

        if (text is null)
        {
            if (key.Scheme is "http" or "https" && !_missingRemote.Contains(key))
            {
                _missingRemote.Add(key);
            }

            return null;
        }

        // A file or cache source checks the bytes against its own limit before reading; any other text is checked here, at two bytes per character.
        if (owner is not (FileSchemaSource or CachedSchemaSource) && (long)text.Length * 2 > _maxDocumentBytes)
        {
            throw SchemaLimits.TooLarge(key, _maxDocumentBytes);
        }

        if (_texts.Count >= _maxDocuments)
        {
            throw new CfgeditException($"schema refers to more than {_maxDocuments} documents") { Path = key.AbsoluteUri };
        }

        _texts.Add(key, text);
        return text;
    }

    private static SchemaDocument Parse(Uri key, string text)
    {
        SourceText source = SourceText.Create(text, Utf8NoBom, hasBom: false);
        ConfigDocument parsed;
        try
        {
            parsed = ConfigDocument.Parse(source, Jsonc);
        }
        catch (CfgeditException ex)
        {
            throw new CfgeditException(ex.Message, ex) { Path = key.AbsoluteUri, Line = ex.Line, Column = ex.Column };
        }

        Instance root = InstanceView.FromDocument(parsed)
            ?? throw new InvalidOperationException("A JSONC document has no instance view.");
        return new SchemaDocument(key, root, source);
    }
}

/// <summary>The identity of a schema document, shared by every source and by the resolver.</summary>
internal static class SchemaUris
{
    /// <summary>
    /// The document key of a URI: its absolute form without the fragment. An empty fragment (<c>…#</c>) is dropped too, so the two
    /// spellings are one document.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public static Uri DocumentKey(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri)
        {
            throw new ArgumentException($"'{uri.OriginalString}' is not an absolute URI.", nameof(uri));
        }

        return new Uri(uri.GetLeftPart(UriPartial.Query), UriKind.Absolute);
    }
}

/// <summary>The size limit messages, shared by the sources and the resolver.</summary>
internal static class SchemaLimits
{
    private const int Megabyte = 1024 * 1024;

    /// <summary>The error for a document larger than <paramref name="limit"/> bytes.</summary>
    public static CfgeditException TooLarge(Uri key, int limit) =>
        new($"schema is larger than {SizeText(limit)}") { Path = key.AbsoluteUri };

    private static string SizeText(int bytes) => bytes % Megabyte == 0 ? $"{bytes / Megabyte} MB" : $"{bytes} bytes";
}
