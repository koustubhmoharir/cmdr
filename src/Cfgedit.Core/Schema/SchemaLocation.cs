namespace Cfgedit.Core.Schema;

/// <summary>
/// A place in a schema document: the document, the escaped JSON pointer of the value, the value, the base URI in force there and the
/// resource's dialect and vocabularies. Everything that names a place in a schema uses this.
/// </summary>
internal sealed class SchemaLocation
{
    private Uri? _absoluteUri;

    /// <summary>Creates the location.</summary>
    /// <param name="document">The document the value is in.</param>
    /// <param name="pointer">The escaped JSON pointer of the value from the document root, <c>""</c> for the root.</param>
    /// <param name="json">The value.</param>
    /// <param name="baseUri">The base URI in force at the value, without a fragment.</param>
    /// <param name="context">The dialect and vocabularies of the resource the value is in.</param>
    public SchemaLocation(SchemaDocument document, string pointer, Instance json, Uri baseUri, SchemaContext context)
    {
        Document = document;
        Pointer = pointer;
        Json = json;
        BaseUri = baseUri;
        Context = context;
    }

    /// <summary>The document the value is in.</summary>
    public SchemaDocument Document { get; }

    /// <summary>The escaped JSON pointer of the value from the document root.</summary>
    public string Pointer { get; }

    /// <summary>The value.</summary>
    public Instance Json { get; }

    /// <summary>The base URI in force at the value: the nearest <c>id</c> or <c>$id</c> above it, or the document's URI.</summary>
    public Uri BaseUri { get; }

    /// <summary>The dialect and vocabularies of the resource the value is in.</summary>
    public SchemaContext Context { get; }

    /// <summary>The dialect of the resource.</summary>
    public SchemaDialect Dialect => Context.Dialect;

    /// <summary>The vocabularies active in the resource.</summary>
    public Vocabularies Vocabularies => Context.Vocabularies;

    /// <summary>The URI of the value: the document's URI with the pointer as the fragment.</summary>
    public Uri AbsoluteUri => _absoluteUri ??= new Uri(Document.Uri.AbsoluteUri + "#" + SchemaPointer.ToUriFragment(Pointer));

    /// <summary>The URI of one keyword of this value: the value's pointer plus the keyword name.</summary>
    public Uri KeywordUri(string keyword) =>
        new(Document.Uri.AbsoluteUri + "#" + SchemaPointer.ToUriFragment(SchemaPointer.Append(Pointer, keyword)));
}
