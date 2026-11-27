using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Serves schema documents from an in-memory map of URI to text. Keys are document keys (see <see cref="SchemaResolver"/>): a
/// fragment on a key is ignored, so <c>…/schema#</c> and <c>…/schema</c> are one document. Used by tests, and for the test
/// suite's remote documents through <see cref="FromDirectory"/>.
/// </summary>
public sealed class MapSchemaSource : ISchemaSource
{
    private readonly Dictionary<Uri, string> _documents;

    /// <summary>Creates the source.</summary>
    /// <param name="documents">The documents, by URI string. Each key must be an absolute URI.</param>
    /// <exception cref="ArgumentNullException"><paramref name="documents"/> is null, or a key or text is null.</exception>
    /// <exception cref="ArgumentException">A key is not an absolute URI, or two keys name the same document.</exception>
    public MapSchemaSource(IReadOnlyDictionary<string, string> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        _documents = new Dictionary<Uri, string>();
        foreach (KeyValuePair<string, string> pair in documents)
        {
            ArgumentNullException.ThrowIfNull(pair.Value);
            if (!Uri.TryCreate(pair.Key, UriKind.Absolute, out Uri? uri))
            {
                throw new ArgumentException($"'{pair.Key}' is not an absolute URI", nameof(documents));
            }

            Uri key = SchemaUris.DocumentKey(uri);
            if (!_documents.TryAdd(key, pair.Value))
            {
                throw new ArgumentException($"more than one document has the URI '{key.AbsoluteUri}'", nameof(documents));
            }
        }
    }

    /// <summary>
    /// Maps every <c>*.json</c> file under <paramref name="directory"/>, recursively, to a URI: <paramref name="baseUri"/> plus the
    /// file's path relative to the directory, with <c>/</c> separators. For example, <c>draft7/subSchemas.json</c> under a base of
    /// <c>http://localhost:1234/</c> is <c>http://localhost:1234/draft7/subSchemas.json</c>.
    /// </summary>
    /// <param name="directory">The folder to read. Its files are read now, not when they are loaded.</param>
    /// <param name="baseUri">The absolute URI that the folder stands for. A trailing <c>/</c> is added when it is missing.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="baseUri"/> is not absolute.</exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="directory"/> does not exist.</exception>
    public static MapSchemaSource FromDirectory(string directory, Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(baseUri);
        if (!baseUri.IsAbsoluteUri)
        {
            throw new ArgumentException("The base URI must be absolute.", nameof(baseUri));
        }

        string root = Path.GetFullPath(directory);
        string prefix = baseUri.AbsoluteUri.EndsWith('/') ? baseUri.AbsoluteUri : baseUri.AbsoluteUri + "/";
        var documents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            string[] segments = relative.Split('/');
            string uri = prefix + string.Join('/', segments.Select(Uri.EscapeDataString));
            documents.Add(uri, File.ReadAllText(file, Encoding.UTF8));
        }

        return new MapSchemaSource(documents);
    }

    /// <summary>The text of the document at <paramref name="uri"/>, or null when this source does not have it.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public string? Load(Uri uri)
    {
        return _documents.TryGetValue(SchemaUris.DocumentKey(uri), out string? text) ? text : null;
    }
}
