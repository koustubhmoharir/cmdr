namespace Cfgedit.Core.Schema;

/// <summary>
/// Gives the text of a schema document by its URI. <see cref="SchemaResolver"/> asks its sources in order. A source is
/// responsible for the URIs it has: it returns null for any other URI, so that the next source can answer.
/// </summary>
public interface ISchemaSource
{
    /// <summary>
    /// Gives the text of the document at <paramref name="uri"/>. The URI is a document key: absolute, without a fragment (see
    /// <see cref="SchemaResolver"/>). A fragment on the URI given is ignored.
    /// </summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <returns>The document's text, or null when this source does not have the document.</returns>
    /// <exception cref="CfgeditException">
    /// The source has the document but cannot read it. <see cref="CfgeditException.Path"/> is the URI string.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    string? Load(Uri uri);
}
