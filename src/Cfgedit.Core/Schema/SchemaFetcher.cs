using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>The outcome of fetching a remote schema document. See <see cref="SchemaFetcher.FetchAsync(Uri, CancellationToken)"/>.</summary>
public abstract record FetchResult
{
    /// <summary>The document was fetched: its bytes as served, and the validators the server sent.</summary>
    /// <param name="Body">The bytes as served, at most the size limit.</param>
    /// <param name="ETag">The ETag header, as sent, or null.</param>
    /// <param name="LastModified">The Last-Modified header, as sent, or null.</param>
    public sealed record Fetched(byte[] Body, string? ETag, string? LastModified) : FetchResult;

    /// <summary>The server answered 304 to a conditional request for a stale entry: the entry is still current.</summary>
    public sealed record NotModified : FetchResult;

    /// <summary>The document was not fetched.</summary>
    /// <param name="Message">Why: the HTTP status, a timeout, a document too large, a refused or looping redirect, or an address that is not https.</param>
    public sealed record Failed(string Message) : FetchResult;
}

/// <summary>
/// Fetches a remote schema document over https, with the rules of cfgedit's remote policy: only https (plain http only when a test allows it), redirects
/// followed by hand (at most <see cref="MaxRedirects"/>, each to https, no loop), a timeout for the whole fetch, the body read with the size limit as it
/// streams, and a <c>User-Agent</c> that names only cfgedit. No cookies, no referrer and no credentials are sent. A conditional request is sent for a
/// stale cache entry (<c>If-None-Match</c>, <c>If-Modified-Since</c>). Network problems are a <see cref="FetchResult.Failed"/>, not an exception.
/// </summary>
public sealed class SchemaFetcher : IDisposable
{
    /// <summary>The most redirects followed for one fetch.</summary>
    public const int MaxRedirects = 5;

    /// <summary>The default time for one whole fetch, including the body.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _client;
    private readonly HttpMessageHandler? _ownedHandler;
    private readonly TimeSpan _timeout;
    private readonly bool _allowHttp;

    /// <summary>The <c>User-Agent</c> header: <c>cfgedit/&lt;version&gt;</c>, the version of the assembly's informational version.</summary>
    public static string UserAgent { get; } = "cfgedit/" + ApplicationVersion();

    /// <summary>Creates the fetcher.</summary>
    /// <param name="handler">
    /// The message handler, which the fetcher does not dispose. Null uses a <see cref="SocketsHttpHandler"/> with automatic redirects and cookies off, which
    /// the fetcher owns and disposes.
    /// </param>
    /// <param name="timeout">The time for one whole fetch. Null is <see cref="DefaultTimeout"/>.</param>
    /// <param name="allowHttp">
    /// Allows plain <c>http</c> addresses. For tests only: the application never passes true.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
    public SchemaFetcher(HttpMessageHandler? handler = null, TimeSpan? timeout = null, bool allowHttp = false)
    {
        _timeout = timeout ?? DefaultTimeout;
        if (_timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout is not positive.");
        }

        _allowHttp = allowHttp;
        if (handler is null)
        {
            var owned = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };
            _ownedHandler = owned;
            handler = owned;
        }

        _client = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>Fetches the document with no conditional request.</summary>
    /// <param name="uri">The absolute address of the document.</param>
    /// <param name="cancellationToken">Cancels the fetch. A cancellation by the caller is an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The outcome. Network problems, timeouts and HTTP errors are <see cref="FetchResult.Failed"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    public Task<FetchResult> FetchAsync(Uri uri, CancellationToken cancellationToken) => FetchAsync(uri, null, cancellationToken);

    /// <summary>
    /// Fetches the document. For a stale cache entry the request is conditional on the entry's validators: a 304 answer is <see cref="FetchResult.NotModified"/>.
    /// </summary>
    /// <param name="uri">The absolute address of the document.</param>
    /// <param name="stale">The cache entry being revalidated, or null for a plain fetch.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    public async Task<FetchResult> FetchAsync(Uri uri, CachedEntry? stale, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri)
        {
            return new FetchResult.Failed("the schema address is not absolute");
        }

        if (!IsAllowedScheme(uri))
        {
            return new FetchResult.Failed($"the schema address is {uri.Scheme}, and only https is fetched");
        }

        using var timeout = new CancellationTokenSource(_timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await FollowAsync(uri, stale, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new FetchResult.Failed($"timed out after {_timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds");
        }
        catch (HttpRequestException ex)
        {
            return new FetchResult.Failed($"the schema cannot be fetched: {ex.Message}");
        }
        catch (IOException ex)
        {
            return new FetchResult.Failed($"the schema cannot be read: {ex.Message}");
        }
    }

    /// <summary>Releases the connection pool, and the handler when the fetcher made it.</summary>
    public void Dispose()
    {
        _client.Dispose();
        _ownedHandler?.Dispose();
    }

    // Sends the request for each address in turn: a redirect is followed while the count and the scheme allow, and any other answer is read.
    private async Task<FetchResult> FollowAsync(Uri start, CachedEntry? stale, CancellationToken token)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        Uri current = start;
        int redirects = 0;
        while (true)
        {
            if (!visited.Add(current.AbsoluteUri))
            {
                return new FetchResult.Failed("the schema's redirects loop");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            if (stale?.ETag is { } etag)
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            }

            if (stale?.LastModified is { } since)
            {
                request.Headers.TryAddWithoutValidation("If-Modified-Since", since);
            }

            using HttpResponseMessage response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (IsRedirect(response.StatusCode))
            {
                if (response.Headers.Location is not { } location)
                {
                    return new FetchResult.Failed($"HTTP {(int)response.StatusCode} without a Location");
                }

                if (redirects == MaxRedirects)
                {
                    return new FetchResult.Failed($"too many redirects: more than {MaxRedirects}");
                }

                var next = new Uri(current, location);
                if (!IsAllowedScheme(next))
                {
                    return new FetchResult.Failed($"redirect to {next.Scheme} refused: only https is fetched");
                }

                redirects++;
                current = next;
                continue;
            }

            if (response.StatusCode == HttpStatusCode.NotModified && stale is not null)
            {
                return new FetchResult.NotModified();
            }

            if (!response.IsSuccessStatusCode)
            {
                return new FetchResult.Failed(StatusMessage(response));
            }

            return await ReadBodyAsync(response, token).ConfigureAwait(false);
        }
    }

    // The body, read with a running count: a Content-Length that says more than the limit is refused before reading, and so is a body that grows
    // past it (a Content-Length that is absent or wrong does not change that).
    private static async Task<FetchResult> ReadBodyAsync(HttpResponseMessage response, CancellationToken token)
    {
        const long max = SchemaResolver.MaxDocumentBytes;
        if (response.Content.Headers.ContentLength is { } declared && declared > max)
        {
            return new FetchResult.Failed(TooLarge);
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var body = new MemoryStream();
        byte[] buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > max)
            {
                return new FetchResult.Failed(TooLarge);
            }

            body.Write(buffer, 0, read);
        }

        string? etag = response.Headers.ETag?.ToString();
        string? lastModified = response.Content.Headers.TryGetValues("Last-Modified", out IEnumerable<string>? values) ? values.FirstOrDefault() : null;
        return new FetchResult.Fetched(body.ToArray(), etag, lastModified);
    }

    private const string TooLarge = "the schema is larger than 10 MB";

    // https always; http only when the fetcher was made to allow it.
    private bool IsAllowedScheme(Uri uri) => uri.Scheme == Uri.UriSchemeHttps || (_allowHttp && uri.Scheme == Uri.UriSchemeHttp);

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    // "HTTP 404 Not Found": the reason phrase the server sent, or the status name spaced out when there is none (HTTP/2 sends none).
    private static string StatusMessage(HttpResponseMessage response)
    {
        string reason = string.IsNullOrWhiteSpace(response.ReasonPhrase)
            ? SpacedName(response.StatusCode.ToString())
            : response.ReasonPhrase.Trim();
        return $"HTTP {(int)response.StatusCode} {reason}";
    }

    // "NotFound" becomes "Not Found".
    private static string SpacedName(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (int index = 0; index < name.Length; index++)
        {
            if (index > 0 && char.IsUpper(name[index]))
            {
                text.Append(' ');
            }

            text.Append(name[index]);
        }

        return text.ToString();
    }

    private static string ApplicationVersion()
    {
        string? informational = typeof(SchemaFetcher).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return "0";
        }

        // A source-link suffix ("+commit") is not part of the version.
        int plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? informational : informational[..plus];
    }
}
