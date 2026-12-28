using System.Text;
using Cfgedit.Core.Schema;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The schema cache: a round trip, every kind of broken entry being a miss, staleness on a fake clock, touch on a 304, the write errors that are returned,
/// and the cache-backed source that serves only http and https. Each test uses its own folder under the temporary folder: nothing touches the user's cache.
/// </summary>
public sealed class SchemaCacheTests : IDisposable
{
    private static readonly Uri SchemaUri = new("https://example.test/app.schema.json");

    private static readonly DateTimeOffset Start = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-schema-cache-{Guid.NewGuid():N}");
    private readonly FakeTime _time = new() { Now = Start };

    /// <inheritdoc/>
    public void Dispose()
    {
        if (File.Exists(_folder))
        {
            File.Delete(_folder);
        }

        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private SchemaCache Cache => new(_folder, _time);

    private static byte[] Body(string text) => Encoding.UTF8.GetBytes(text);

    private string FileOf(string extension)
    {
        string[] files = Directory.GetFiles(_folder, "*" + extension);
        Assert.Single(files);
        return files[0];
    }

    [Fact]
    public void A_written_entry_reads_back_with_its_bytes_text_fetch_time_and_validators()
    {
        byte[] body = Body("{ \"type\": \"object\" }");

        Assert.Null(Cache.Write(SchemaUri, body, "\"v1\"", "Tue, 01 Nov 2026 11:00:00 GMT"));

        CachedEntry? entry = Cache.TryRead(SchemaUri);
        Assert.NotNull(entry);
        Assert.Equal(body, entry.Bytes);
        Assert.Equal("{ \"type\": \"object\" }", entry.Text);
        Assert.Equal(SchemaUri, entry.Uri);
        Assert.Equal(Start, entry.Fetched);
        Assert.Equal("\"v1\"", entry.ETag);
        Assert.Equal("Tue, 01 Nov 2026 11:00:00 GMT", entry.LastModified);
        Assert.False(entry.IsStale);
    }

    [Fact]
    public void The_entry_of_a_uri_is_found_with_its_fragment_or_without()
    {
        Assert.Null(Cache.Write(new Uri("https://example.test/app.schema.json#"), Body("{}"), null, null));

        Assert.NotNull(Cache.TryRead(SchemaUri));
        Assert.NotNull(Cache.TryRead(new Uri("https://example.test/app.schema.json#frag")));
    }

    [Fact]
    public void A_missing_entry_is_null_and_a_relative_or_null_uri_is_null_too()
    {
        Assert.Null(Cache.TryRead(SchemaUri));
        Assert.Null(Cache.TryRead(new Uri("schema.json", UriKind.Relative)));
    }

    [Fact]
    public void An_entry_with_no_meta_file_is_a_miss()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));
        File.Delete(FileOf(".meta"));

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void An_entry_with_no_body_file_is_a_miss()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));
        File.Delete(FileOf(".body"));

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void A_meta_file_that_is_not_json_is_a_miss()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));
        File.WriteAllText(FileOf(".meta"), "{ not json");

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void A_meta_file_that_names_another_uri_is_a_miss()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));
        string meta = FileOf(".meta");
        string text = File.ReadAllText(meta).Replace("https://example.test/app.schema.json", "https://example.test/other.schema.json", StringComparison.Ordinal);
        File.WriteAllText(meta, text);

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void A_truncated_body_is_a_miss()
    {
        byte[] body = Body("{ \"type\": \"object\", \"properties\": {} }");
        Assert.Null(Cache.Write(SchemaUri, body, null, null));
        File.WriteAllBytes(FileOf(".body"), body[..(body.Length / 2)]);

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void A_body_changed_to_another_of_the_same_length_is_a_miss()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{\"a\": 1}"), null, null));
        File.WriteAllBytes(FileOf(".body"), Body("{\"a\": 2}"));

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void A_meta_file_with_no_hash_is_a_miss()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));
        File.WriteAllText(FileOf(".meta"), "{ \"uri\": \"https://example.test/app.schema.json\", \"fetched\": \"2026-11-01T12:00:00.0000000+00:00\" }");

        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void An_entry_is_stale_after_seven_days_and_is_still_served()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));

        _time.Now = Start.AddDays(6);
        CachedEntry? young = Cache.TryRead(SchemaUri);
        _time.Now = Start.AddDays(8);
        CachedEntry? old = Cache.TryRead(SchemaUri);

        Assert.NotNull(young);
        Assert.False(young.IsStale);
        Assert.NotNull(old);
        Assert.True(old.IsStale);
        Assert.Equal("{}", old.Text);
    }

    [Fact]
    public void Touch_on_a_not_modified_answer_renews_the_fetch_time_and_keeps_the_body_and_validators()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{\"a\": 1}"), "\"v1\"", "Tue, 01 Nov 2026 11:00:00 GMT"));
        _time.Now = Start.AddDays(8);
        Assert.True(Cache.TryRead(SchemaUri)?.IsStale);

        string? error = Cache.Touch(SchemaUri);

        Assert.Null(error);
        CachedEntry? entry = Cache.TryRead(SchemaUri);
        Assert.NotNull(entry);
        Assert.False(entry.IsStale);
        Assert.Equal(_time.Now, entry.Fetched);
        Assert.Equal("{\"a\": 1}", entry.Text);
        Assert.Equal("\"v1\"", entry.ETag);
        Assert.Equal("Tue, 01 Nov 2026 11:00:00 GMT", entry.LastModified);
    }

    [Fact]
    public void Touch_of_an_entry_that_is_not_there_is_an_error_message()
    {
        string? error = Cache.Touch(SchemaUri);

        Assert.Equal("the schema is not in the cache", error);
    }

    [Fact]
    public void A_write_that_cannot_create_the_folder_returns_the_error_and_does_not_throw()
    {
        File.WriteAllText(_folder, "not a folder");

        string? error = Cache.Write(SchemaUri, Body("{}"), null, null);

        Assert.NotNull(error);
        Assert.StartsWith("the schema cache cannot be written: ", error, StringComparison.Ordinal);
        Assert.Null(Cache.TryRead(SchemaUri));
    }

    [Fact]
    public void A_body_larger_than_the_size_limit_is_refused_by_the_write()
    {
        var body = new byte[SchemaResolver.MaxDocumentBytes + 1];

        string? error = Cache.Write(SchemaUri, body, null, null);

        Assert.Equal("the schema is too large to cache", error);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void A_non_absolute_uri_is_refused_by_the_write_and_the_touch()
    {
        Assert.Equal("the schema address is not absolute", Cache.Write(new Uri("relative.json", UriKind.Relative), Body("{}"), null, null));
        Assert.Equal("the schema address is not absolute", Cache.Touch(new Uri("relative.json", UriKind.Relative)));
    }

    [Fact]
    public void The_default_folder_is_schema_cache_beside_the_settings_file()
    {
        // Only the path is computed here: the folder itself is not created or read.
        string? folder = SchemaCache.DefaultFolder();

        if (folder is not null)
        {
            Assert.EndsWith(Path.Combine("cfgedit", "schema-cache"), folder, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_cached_source_serves_a_cached_https_document_and_no_other()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{\"title\": \"cached\"}"), null, null));
        var source = new CachedSchemaSource(Cache);

        Assert.Equal("{\"title\": \"cached\"}", source.Load(SchemaUri));
        Assert.Null(source.Load(new Uri("https://example.test/missing.json")));
        Assert.Null(source.Load(new Uri("http://example.test/app.schema.json")));
        Assert.Null(source.Load(new Uri(Path.Combine(_folder, "app.schema.json"))));
    }

    [Fact]
    public void The_cached_source_without_a_cache_serves_nothing()
    {
        var source = new CachedSchemaSource(null);

        Assert.Null(source.Load(SchemaUri));
    }

    [Fact]
    public void A_resolver_with_the_cached_source_loads_a_cached_remote_document_and_records_a_missing_one()
    {
        Assert.Null(Cache.Write(SchemaUri, Body("{}"), null, null));
        var resolver = new SchemaResolver([new CachedSchemaSource(Cache)]);

        SchemaDocument document = resolver.Load(SchemaUri);
        Assert.Empty(resolver.MissingRemote);
        Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("https://example.test/none.json")));

        Uri missing = Assert.Single(resolver.MissingRemote);
        Assert.Equal("https://example.test/none.json", missing.AbsoluteUri);
        Assert.Equal(SchemaUri, document.Uri);
    }

    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void A_write_makes_its_folder_as_the_folders_of_the_user_are_made()
    {
        // UnixOwnership.CreateDirectory gives the folder to the user who ran sudo, which only root can show.
        var made = new List<string>();
        SchemaCache cache = Cache;
        Assert.Equal((Action<string>)Shared.Core.UnixOwnership.CreateDirectory, cache.CreateFolder);
        cache.CreateFolder = folder =>
        {
            made.Add(folder);
            Directory.CreateDirectory(folder);
        };

        Assert.Null(cache.Write(SchemaUri, Body("{}"), null, null));

        Assert.Equal([_folder], made);
    }
}
