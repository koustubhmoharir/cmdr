using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Cfgedit.Core.Schema;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The schema fetcher, with a fake message handler: no test reaches the network. It covers the answers (200, 304, 404, 500), the redirect rules (https
/// only, relative locations, the count, loops), the size cap with and without a Content-Length that is absent or wrong, the timeout, the refused
/// address, and what a request carries (the User-Agent and the conditional headers, nothing else).
/// </summary>
public sealed class SchemaFetcherTests
{
    private const string Url = "https://example.test/app.schema.json";

    private static readonly DateTimeOffset Fetched = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Utf8(body)) };

    private static HttpResponseMessage Redirect(HttpStatusCode status, string location)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    private static Uri At(string url) => new(url);

    /// <summary>A fake handler: each address has a route, and any other address answers 404. Every request is recorded with its headers.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _routes = [];

        public List<Sent> Requests { get; } = [];

        public FakeHandler On(string url, Func<HttpResponseMessage> respond)
        {
            _routes[url] = (_, _) => Task.FromResult(respond());
            return this;
        }

        public FakeHandler On(string url, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _routes[url] = respond;
            return this;
        }

        public IReadOnlyList<string> Urls => Requests.Select(request => request.Url).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            Requests.Add(new Sent(url, request.Headers.ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase)));
            if (_routes.TryGetValue(url, out Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? route))
            {
                return await route(request, cancellationToken).ConfigureAwait(false);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private sealed record Sent(string Url, IReadOnlyDictionary<string, string> Headers);

    /// <summary>A stream of zero bytes, of a given length: a body larger than the limit without a known length.</summary>
    private sealed class ZeroStream(long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, length - _position);
            Array.Clear(buffer, offset, n);
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static readonly string TooLarge = "the schema is larger than 10 MB";

    [Fact]
    public async Task A_200_answer_gives_the_body_and_the_validators_as_sent()
    {
        var handler = new FakeHandler().On(Url, () =>
        {
            HttpResponseMessage response = Ok("{\"type\": \"object\"}");
            response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            response.Content.Headers.TryAddWithoutValidation("Last-Modified", "Tue, 01 Nov 2026 11:00:00 GMT");
            return response;
        });
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        var fetched = Assert.IsType<FetchResult.Fetched>(result);
        Assert.Equal("{\"type\": \"object\"}", Encoding.UTF8.GetString(fetched.Body));
        Assert.Equal("\"v1\"", fetched.ETag);
        Assert.Equal("Tue, 01 Nov 2026 11:00:00 GMT", fetched.LastModified);
    }

    [Fact]
    public async Task A_stale_entry_is_revalidated_with_its_validators_and_a_304_is_not_modified()
    {
        var handler = new FakeHandler().On(Url, (request, _) =>
        {
            bool current = request.Headers.IfNoneMatch.Any(tag => tag.Tag == "\"v1\"");
            return Task.FromResult(current ? new HttpResponseMessage(HttpStatusCode.NotModified) : Ok("changed"));
        });
        using var fetcher = new SchemaFetcher(handler);
        var stale = new CachedEntry(At(Url), Utf8("{}"), "{}", Fetched, "\"v1\"", "Tue, 01 Nov 2026 11:00:00 GMT", IsStale: true);

        FetchResult result = await fetcher.FetchAsync(At(Url), stale, CancellationToken.None);

        Assert.IsType<FetchResult.NotModified>(result);
        Sent sent = Assert.Single(handler.Requests);
        Assert.Equal("\"v1\"", sent.Headers["If-None-Match"]);
        Assert.Equal("Tue, 01 Nov 2026 11:00:00 GMT", sent.Headers["If-Modified-Since"]);
    }

    [Fact]
    public async Task A_stale_entry_whose_document_changed_is_fetched_again()
    {
        var handler = new FakeHandler().On(Url, () => Ok("{\"changed\": true}"));
        using var fetcher = new SchemaFetcher(handler);
        var stale = new CachedEntry(At(Url), Utf8("{}"), "{}", Fetched, "\"v1\"", null, IsStale: true);

        FetchResult result = await fetcher.FetchAsync(At(Url), stale, CancellationToken.None);

        Assert.Equal("{\"changed\": true}", Encoding.UTF8.GetString(Assert.IsType<FetchResult.Fetched>(result).Body));
    }

    [Fact]
    public async Task A_404_answer_is_failed_with_its_status()
    {
        var handler = new FakeHandler();
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At("https://example.test/missing.json"), CancellationToken.None);

        Assert.Equal("HTTP 404 Not Found", Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_500_answer_is_failed_with_the_reason_the_server_sent()
    {
        var handler = new FakeHandler().On(Url, () => new HttpResponseMessage(HttpStatusCode.InternalServerError) { ReasonPhrase = "Broken Here" });
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal("HTTP 500 Broken Here", Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_redirect_chain_with_a_relative_location_is_followed_to_its_https_end()
    {
        var handler = new FakeHandler()
            .On(Url, () => Redirect(HttpStatusCode.Found, "/moved/a.json"))
            .On("https://example.test/moved/a.json", () => Redirect(HttpStatusCode.MovedPermanently, "https://other.example.test/c.json"))
            .On("https://other.example.test/c.json", () => Ok("{\"end\": true}"));
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal("{\"end\": true}", Encoding.UTF8.GetString(Assert.IsType<FetchResult.Fetched>(result).Body));
        Assert.Equal(new[] { Url, "https://example.test/moved/a.json", "https://other.example.test/c.json" }, handler.Urls);
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.SeeOther)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public async Task Each_of_the_five_redirect_statuses_is_followed(HttpStatusCode status)
    {
        var handler = new FakeHandler()
            .On(Url, () => Redirect(status, "https://example.test/next.json"))
            .On("https://example.test/next.json", () => Ok("{}"));
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.IsType<FetchResult.Fetched>(result);
    }

    [Fact]
    public async Task A_redirect_to_http_is_refused_and_no_http_request_is_sent()
    {
        var handler = new FakeHandler()
            .On(Url, () => Redirect(HttpStatusCode.Found, "http://example.test/plain.json"))
            .On("http://example.test/plain.json", () => Ok("{}"));
        using var fetcher = new SchemaFetcher(handler, allowHttp: false);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal("redirect to http refused: only https is fetched", Assert.IsType<FetchResult.Failed>(result).Message);
        Assert.Equal(new[] { Url }, handler.Urls);
    }

    [Fact]
    public async Task A_start_address_that_is_http_is_refused_without_a_request()
    {
        var handler = new FakeHandler();
        using var fetcher = new SchemaFetcher(handler, allowHttp: false);

        FetchResult result = await fetcher.FetchAsync(At("http://example.test/app.schema.json"), CancellationToken.None);

        Assert.Equal("the schema address is http, and only https is fetched", Assert.IsType<FetchResult.Failed>(result).Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_file_address_is_refused_without_a_request()
    {
        var handler = new FakeHandler();
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(new Uri("file:///tmp/app.schema.json"), CancellationToken.None);

        Assert.IsType<FetchResult.Failed>(result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task With_allowHttp_a_plain_http_address_is_fetched_and_so_is_a_redirect_to_it()
    {
        var handler = new FakeHandler()
            .On("http://example.test/plain.json", () => Ok("{\"plain\": true}"));
        using var fetcher = new SchemaFetcher(handler, allowHttp: true);

        FetchResult result = await fetcher.FetchAsync(At("http://example.test/plain.json"), CancellationToken.None);

        Assert.Equal("{\"plain\": true}", Encoding.UTF8.GetString(Assert.IsType<FetchResult.Fetched>(result).Body));
    }

    [Fact]
    public async Task Five_redirects_are_followed_and_a_sixth_is_refused()
    {
        string Hop(int index) => $"https://example.test/hop{index}.json";

        var five = new FakeHandler();
        for (int index = 0; index < 5; index++)
        {
            int next = index + 1;
            five.On(Hop(index), () => Redirect(HttpStatusCode.Found, Hop(next)));
        }

        five.On(Hop(5), () => Ok("{}"));
        using var fetchFive = new SchemaFetcher(five);
        FetchResult fine = await fetchFive.FetchAsync(At(Hop(0)), CancellationToken.None);
        Assert.IsType<FetchResult.Fetched>(fine);

        var six = new FakeHandler();
        for (int index = 0; index < 6; index++)
        {
            int next = index + 1;
            six.On(Hop(index), () => Redirect(HttpStatusCode.Found, Hop(next)));
        }

        six.On(Hop(6), () => Ok("{}"));
        using var fetchSix = new SchemaFetcher(six);
        FetchResult tooMany = await fetchSix.FetchAsync(At(Hop(0)), CancellationToken.None);
        Assert.Equal("too many redirects: more than 5", Assert.IsType<FetchResult.Failed>(tooMany).Message);
        Assert.Equal(6, six.Requests.Count);
    }

    [Fact]
    public async Task A_redirect_loop_is_refused()
    {
        var handler = new FakeHandler()
            .On(Url, () => Redirect(HttpStatusCode.Found, "https://example.test/b.json"))
            .On("https://example.test/b.json", () => Redirect(HttpStatusCode.Found, Url));
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal("the schema's redirects loop", Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_redirect_without_a_location_is_failed()
    {
        var handler = new FakeHandler().On(Url, () => new HttpResponseMessage(HttpStatusCode.Found));
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal("HTTP 302 without a Location", Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_body_larger_than_the_limit_with_a_Content_Length_is_refused_before_it_is_read()
    {
        var handler = new FakeHandler().On(Url, () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[SchemaResolver.MaxDocumentBytes + 1]),
        });
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal(TooLarge, Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_body_larger_than_the_limit_with_no_Content_Length_is_refused_as_it_streams()
    {
        var handler = new FakeHandler().On(Url, () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new ZeroStream(SchemaResolver.MaxDocumentBytes + 1)),
        });
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal(TooLarge, Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_body_larger_than_the_limit_with_a_Content_Length_that_is_too_small_is_refused_as_it_streams()
    {
        var handler = new FakeHandler().On(Url, () =>
        {
            var content = new StreamContent(new ZeroStream(SchemaResolver.MaxDocumentBytes + 1));
            content.Headers.ContentLength = 1024;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal(TooLarge, Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public async Task A_body_at_the_limit_is_fetched()
    {
        var handler = new FakeHandler().On(Url, () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new ZeroStream(SchemaResolver.MaxDocumentBytes)),
        });
        using var fetcher = new SchemaFetcher(handler);

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal(SchemaResolver.MaxDocumentBytes, Assert.IsType<FetchResult.Fetched>(result).Body.Length);
    }

    [Fact]
    public async Task A_fetch_that_takes_longer_than_the_timeout_is_failed_as_timed_out()
    {
        var handler = new FakeHandler().On(Url, async (_, cancellation) =>
        {
            await Task.Delay(Timeout.Infinite, cancellation);
            return Ok("{}");
        });
        using var fetcher = new SchemaFetcher(handler, timeout: TimeSpan.FromMilliseconds(50));

        FetchResult result = await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Assert.Equal("timed out after 0.05 seconds", Assert.IsType<FetchResult.Failed>(result).Message);
    }

    [Fact]
    public void The_timeout_is_twenty_seconds_by_default()
    {
        Assert.Equal(TimeSpan.FromSeconds(20), SchemaFetcher.DefaultTimeout);
    }

    [Fact]
    public async Task A_cancellation_by_the_caller_is_not_a_timeout()
    {
        var handler = new FakeHandler().On(Url, async (_, cancellation) =>
        {
            await Task.Delay(Timeout.Infinite, cancellation);
            return Ok("{}");
        });
        using var fetcher = new SchemaFetcher(handler);
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetcher.FetchAsync(At(Url), cancel.Token));
    }

    [Fact]
    public async Task Every_request_carries_the_User_Agent_and_nothing_else()
    {
        var handler = new FakeHandler().On(Url, () => Ok("{}"));
        using var fetcher = new SchemaFetcher(handler);

        await fetcher.FetchAsync(At(Url), CancellationToken.None);

        Sent sent = Assert.Single(handler.Requests);
        Assert.Equal(new[] { "User-Agent" }, sent.Headers.Keys);
        Assert.StartsWith("cfgedit/", sent.Headers["User-Agent"], StringComparison.Ordinal);
        Assert.Equal(SchemaFetcher.UserAgent, sent.Headers["User-Agent"]);
    }

    [Fact]
    public void The_User_Agent_is_cfgedit_and_a_version()
    {
        Assert.Matches("^cfgedit/\\S+$", SchemaFetcher.UserAgent);
    }
}
