namespace Cfgedit.Core.Schema;

/// <summary>
/// Serves <c>http</c> and <c>https</c> documents from the <see cref="SchemaCache"/>, and only from it: nothing is fetched here. A document that is not
/// in the cache, or whose entry is broken (or larger than the size limit), is null, so that the resolver records it as missing and the caller can
/// offer to fetch it. A stale entry is served. Other schemes are not this source's and return null.
/// </summary>
public sealed class CachedSchemaSource : ISchemaSource
{
    private readonly SchemaCache? _cache;

    /// <summary>Creates the source.</summary>
    /// <param name="cache">The cache to read. Null means there is no cache, so no remote document is served.</param>
    public CachedSchemaSource(SchemaCache? cache)
    {
        _cache = cache;
    }

    /// <summary>The cached text of a remote document, or null when the URI is not http or https, or the cache has no valid entry for it.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public string? Load(Uri uri)
    {
        Uri key = SchemaUris.DocumentKey(uri);
        if (key.Scheme is not ("http" or "https") || _cache is null)
        {
            return null;
        }

        CachedEntry? entry = _cache.TryRead(key);
        return _cache.TryRead(key)?.Text;
    }
}
