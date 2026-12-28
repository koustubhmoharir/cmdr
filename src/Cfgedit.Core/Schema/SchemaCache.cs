using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// A document that the schema cache holds: its bytes as served, its text, when it was fetched, and its validators. <see cref="IsStale"/> is true when it
/// was fetched more than <see cref="SchemaCache.StaleAfter"/> before the time the entry was read. A stale entry is still served.
/// </summary>
/// <param name="Uri">The document's key (its absolute URI without the fragment).</param>
/// <param name="Bytes">The bytes as served.</param>
/// <param name="Text">The text of the bytes, decoded as a config file is.</param>
/// <param name="Fetched">When the document was fetched, UTC.</param>
/// <param name="ETag">The ETag the server sent, or null.</param>
/// <param name="LastModified">The Last-Modified value the server sent, as it was sent, or null.</param>
/// <param name="IsStale">Whether the entry is older than <see cref="SchemaCache.StaleAfter"/>.</param>
public sealed record CachedEntry(Uri Uri, byte[] Bytes, string Text, DateTimeOffset Fetched, string? ETag, string? LastModified, bool IsStale);

/// <summary>
/// The cache of remote schema documents: <c>&lt;LocalApplicationData&gt;/cfgedit/schema-cache/</c>, one entry per document URI. An entry is two files
/// named by the SHA-256 of the URI (hex): <c>&lt;hash&gt;.body</c> holds the bytes as served, and <c>&lt;hash&gt;.meta</c> is JSON with the URI, the
/// time it was fetched (UTC), the ETag and Last-Modified the server sent, and the SHA-256 of the body. Writes go through <see cref="AtomicFile"/>,
/// the body first and then the meta, so an entry is valid only with both files, a matching URI and a matching hash. A broken entry (a missing file,
/// a meta that does not parse, another URI, a truncated or changed body) is a miss. Reading never throws; a write returns its error.
/// </summary>
public sealed class SchemaCache
{
    /// <summary>The age after which an entry is stale: it is served, and revalidated in the background when its host is allowed.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(7);

    private static readonly JsonSerializerOptions MetaOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly string _folder;
    private readonly TimeProvider _time;

    /// <summary>Makes the cache's folder, owned by the user also when run with sudo. A test replaces it.</summary>
    internal Action<string> CreateFolder { get; set; } = UnixOwnership.CreateDirectory;

    /// <summary>Creates the cache over a folder. The folder need not exist: a write creates it.</summary>
    /// <param name="folder">The folder of the entries.</param>
    /// <param name="time">The clock, for the fetch time of a write and the staleness of a read. Null is the system clock.</param>
    /// <exception cref="ArgumentException"><paramref name="folder"/> is null or empty.</exception>
    public SchemaCache(string folder, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        _folder = folder;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// The default folder: <c>schema-cache</c> beside the settings file (the folder of the recent-files store, see <see cref="RecentFiles.DefaultStorePathFor"/>).
    /// Null when there is no local application data folder.
    /// </summary>
    public static string? DefaultFolder()
    {
        string? store = RecentFiles.DefaultStorePathFor("cfgedit");
        string? folder = store is null ? null : Path.GetDirectoryName(store);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "schema-cache");
    }

    /// <summary>The entry of a document, or null when there is none or it is broken. Never throws.</summary>
    /// <param name="uri">The absolute URI of the document. A fragment is ignored.</param>
    public CachedEntry? TryRead(Uri uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return null;
        }

        try
        {
            Uri key = SchemaUris.DocumentKey(uri);
            string stem = Path.Combine(_folder, StemOf(key));
            string bodyPath = stem + ".body";
            string metaPath = stem + ".meta";
            if (!File.Exists(bodyPath) || !File.Exists(metaPath))
            {
                return null;
            }

            Meta meta = JsonSerializer.Deserialize<Meta>(File.ReadAllBytes(metaPath), MetaOptions) ?? throw new InvalidDataException("empty meta");
            if (meta.Uri != key.AbsoluteUri
                || meta.Sha256 is null
                || !DateTimeOffset.TryParse(meta.Fetched, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset fetched))
            {
                return null;
            }

            byte[] body = File.ReadAllBytes(bodyPath);
            if (body.Length > SchemaResolver.MaxDocumentBytes
                || !Convert.ToHexString(SHA256.HashData(body)).Equals(meta.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string text = CfgeditText.Decode(body, key.AbsoluteUri).Text;
            bool stale = _time.GetUtcNow() - fetched.ToUniversalTime() > StaleAfter;
            return new CachedEntry(key, body, text, fetched.ToUniversalTime(), meta.Etag, meta.LastModified, stale);
        }
        catch (Exception)
        {
            // Whatever the cause (I/O, JSON, an undecodable body), a broken entry is a miss and never a failure.
            return null;
        }
    }

    /// <summary>
    /// Stores a fetched document, replacing any entry of the URI. The body is written first, then the meta; both are saved through <see cref="AtomicFile"/>.
    /// </summary>
    /// <param name="uri">The absolute URI of the document. A fragment is ignored.</param>
    /// <param name="body">The bytes as served. Larger than the size limit is refused.</param>
    /// <param name="etag">The ETag the server sent, or null.</param>
    /// <param name="lastModified">The Last-Modified value the server sent, or null.</param>
    /// <returns>Null when the entry was written, or the message of why it was not.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    public string? Write(Uri uri, byte[] body, string? etag, string? lastModified)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return "the schema address is not absolute";
        }

        if (body.Length > SchemaResolver.MaxDocumentBytes)
        {
            return "the schema is too large to cache";
        }

        Uri key = SchemaUris.DocumentKey(uri);
        return Save(key, body, etag, lastModified, _time.GetUtcNow());
    }

    /// <summary>
    /// Records that an entry was revalidated (a 304 answer): its fetch time becomes now, and its body and validators stay. A URI with no entry is an error.
    /// </summary>
    /// <param name="uri">The absolute URI of the document. A fragment is ignored.</param>
    /// <returns>Null when the entry was touched, or the message of why it was not.</returns>
    public string? Touch(Uri uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return "the schema address is not absolute";
        }

        CachedEntry? entry = TryRead(uri);
        if (entry is null)
        {
            return "the schema is not in the cache";
        }

        return Save(entry.Uri, entry.Bytes, entry.ETag, entry.LastModified, _time.GetUtcNow());
    }

    // Writes the body, then the meta, of an entry. Every expected failure is returned as its message.
    private string? Save(Uri key, byte[] body, string? etag, string? lastModified, DateTimeOffset fetched)
    {
        string stem = Path.Combine(_folder, StemOf(key));
        try
        {
            CreateFolder(_folder);
            AtomicFile.WriteExact(stem + ".body", body);
            var meta = new Meta(key.AbsoluteUri, fetched.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), etag, lastModified, Convert.ToHexString(SHA256.HashData(body)));
            // The meta is JSON with camelCase names: uri, fetched, etag, lastModified, sha256.
            AtomicFile.WriteExact(stem + ".meta", JsonSerializer.SerializeToUtf8Bytes(meta, MetaOptions));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or CfgeditException)
        {
            return $"the schema cache cannot be written: {ex.Message}";
        }
    }

    // The file name of an entry: the SHA-256 of the document key's text, in lower-case hex.
    private static string StemOf(Uri key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.AbsoluteUri))).ToLowerInvariant();

    // The JSON of a meta file. Sha256 is the hash of the body, so a truncated body is a miss.
    private sealed record Meta(string Uri, string Fetched, string? Etag, string? LastModified, string? Sha256);
}
