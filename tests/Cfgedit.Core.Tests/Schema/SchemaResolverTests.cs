using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>Loading schema documents: source order, caching, URI identity, limits and errors.</summary>
public sealed class SchemaResolverTests
{
    private static MapSchemaSource Map(params (string Uri, string Text)[] documents)
    {
        return new MapSchemaSource(documents.ToDictionary(document => document.Uri, document => document.Text));
    }

    private static SchemaResolver Resolver(params ISchemaSource[] sources)
    {
        return new SchemaResolver(sources);
    }

    [Fact]
    public void The_first_source_that_has_the_document_wins()
    {
        var first = Map(("http://example.test/s", "{\"title\": \"first\"}"));
        var second = Map(("http://example.test/s", "{\"title\": \"second\"}"));

        SchemaDocument document = Resolver(first, second).Load(new Uri("http://example.test/s"));

        Assert.True(document.Root.TryGetMember("title", out Instance? title));
        Assert.Equal("first", title?.String);
    }

    [Fact]
    public void A_source_later_in_the_list_answers_for_what_the_earlier_ones_lack()
    {
        var first = Map(("http://example.test/a", "{}"));
        var second = Map(("http://example.test/b", "{\"title\": \"b\"}"));

        SchemaDocument document = Resolver(first, second).Load(new Uri("http://example.test/b"));

        Assert.True(document.Root.TryGetMember("title", out Instance? title));
        Assert.Equal("b", title?.String);
    }

    [Fact]
    public void A_second_load_of_the_same_document_returns_the_same_instance_and_asks_no_source_again()
    {
        var counting = new CountingSource(Map(("http://example.test/s", "{}")));
        var resolver = Resolver(counting);

        SchemaDocument first = resolver.Load(new Uri("http://example.test/s"));
        SchemaDocument second = resolver.Load(new Uri("http://example.test/s"));

        Assert.Same(first, second);
        Assert.Equal(1, counting.Calls);
    }

    [Fact]
    public void A_fragment_names_the_same_document_and_an_empty_fragment_too()
    {
        var counting = new CountingSource(Map(("http://example.test/s", "{}")));
        var resolver = Resolver(counting);

        SchemaDocument plain = resolver.Load(new Uri("http://example.test/s"));
        SchemaDocument empty = resolver.Load(new Uri("http://example.test/s#"));
        SchemaDocument named = resolver.Load(new Uri("http://example.test/s#foo"));

        Assert.Same(plain, empty);
        Assert.Same(plain, named);
        Assert.Equal(new Uri("http://example.test/s"), plain.Uri);
        Assert.Equal(1, counting.Calls);
    }

    [Fact]
    public void A_document_nobody_has_is_a_schema_not_found_error_with_its_uri()
    {
        var resolver = Resolver(Map(("http://example.test/other", "{}")));

        CfgeditException ex = Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("http://example.test/missing.json")));

        Assert.Equal("schema not found: http://example.test/missing.json", ex.Message);
        Assert.Equal("http://example.test/missing.json", ex.Path);
    }

    [Fact]
    public void Loading_a_document_beyond_the_limit_is_refused_but_a_loaded_one_still_loads()
    {
        var resolver = new SchemaResolver(
            [Map(("http://example.test/a", "{}"), ("http://example.test/b", "{}"), ("http://example.test/c", "{}"))],
            maxDocuments: 2);
        resolver.Load(new Uri("http://example.test/a"));
        resolver.Load(new Uri("http://example.test/b"));

        Assert.NotNull(resolver.Load(new Uri("http://example.test/a")));
        CfgeditException ex = Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("http://example.test/c")));

        Assert.Equal("schema refers to more than 2 documents", ex.Message);
        Assert.Equal("http://example.test/c", ex.Path);
    }

    [Fact]
    public void A_parse_error_has_the_uri_and_the_line_and_column_of_the_error()
    {
        // The '}' that ends the value is on line 2, column 8: two spaces, then the key, the colon and a space.
        var resolver = Resolver(Map(("http://example.test/bad.json", "{\n  \"a\": }")));

        CfgeditException ex = Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("http://example.test/bad.json")));

        Assert.Equal("http://example.test/bad.json", ex.Path);
        Assert.Equal(2, ex.Line);
        Assert.Equal(8, ex.Column);
        Assert.NotNull(ex.InnerException);
        Assert.Equal(ex.InnerException.Message, ex.Message);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_accepted_because_the_document_is_jsonc()
    {
        var resolver = Resolver(Map(("http://example.test/s", "// a schema\n{\"title\": \"x\",}")));

        SchemaDocument document = resolver.Load(new Uri("http://example.test/s"));

        Assert.Equal(InstanceKind.Object, document.Root.Kind);
        Assert.True(document.Root.TryGetMember("title", out Instance? title));
        Assert.Equal("x", title?.String);
    }

    [Fact]
    public void A_cfgedit_exception_from_a_source_passes_through_unchanged()
    {
        var thrown = new CfgeditException("the source failed") { Path = "http://example.test/s" };
        var resolver = Resolver(new FuncSource(_ => throw thrown));

        CfgeditException caught = Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("http://example.test/s")));

        Assert.Same(thrown, caught);
    }

    [Fact]
    public void A_relative_uri_is_an_argument_error()
    {
        var resolver = Resolver(Map());

        Assert.Throws<ArgumentException>(() => resolver.Load(new Uri("schemas/a.json", UriKind.Relative)));
    }

    [Fact]
    public void Text_from_a_non_file_source_is_limited_to_two_bytes_per_character()
    {
        // '{"a":12}' is 8 characters, 16 bytes at two per character: exactly the limit. '{"a":123}' is 9 characters, 18 bytes.
        var resolver = new SchemaResolver(
            [Map(("http://example.test/a", "{\"a\":12}"), ("http://example.test/b", "{\"a\":123}"))],
            maxDocumentBytes: 16);

        Assert.NotNull(resolver.Load(new Uri("http://example.test/a")));
        CfgeditException ex = Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("http://example.test/b")));

        Assert.Equal("schema is larger than 16 bytes", ex.Message);
        Assert.Equal("http://example.test/b", ex.Path);
    }

    [Fact]
    public void A_position_is_a_one_based_line_and_column()
    {
        var resolver = Resolver(Map(("http://example.test/s", "{\n\"a\": 1}")));

        SchemaDocument document = resolver.Load(new Uri("http://example.test/s"));

        // Offset 2 is the '"' of "a" on line 2; offset 0 is the brace on line 1.
        Assert.Equal((2, 1), document.PositionOf(2));
        Assert.Equal((1, 1), document.PositionOf(0));
    }

    [Fact]
    public void Two_map_entries_for_one_document_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Map(("http://example.test/a", "{}"), ("http://example.test/a#", "{}")));
    }

    private sealed class CountingSource : ISchemaSource
    {
        private readonly ISchemaSource _inner;

        public CountingSource(ISchemaSource inner)
        {
            _inner = inner;
        }

        public int Calls { get; private set; }

        public string? Load(Uri uri)
        {
            Calls++;
            return _inner.Load(uri);
        }
    }

    private sealed class FuncSource : ISchemaSource
    {
        private readonly Func<Uri, string?> _load;

        public FuncSource(Func<Uri, string?> load)
        {
            _load = load;
        }

        public string? Load(Uri uri) => _load(uri);
    }
}

/// <summary>The map source's remote documents, read from the test suite's remotes folder.</summary>
public sealed class MapSchemaSourceTests
{
    private static readonly string Remotes = Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "json-schema-test-suite", "remotes");

    [Fact]
    public void FromDirectory_serves_the_remotes_under_the_base_uri()
    {
        var source = MapSchemaSource.FromDirectory(Remotes, new Uri("http://localhost:1234/"));

        Assert.Contains("\"type\": \"integer\"", source.Load(new Uri("http://localhost:1234/integer.json")));
        Assert.NotNull(source.Load(new Uri("http://localhost:1234/draft2020-12/subSchemas.json")));
        Assert.Null(source.Load(new Uri("http://localhost:1234/no-such-remote.json")));
        Assert.Null(source.Load(new Uri("http://localhost:9999/integer.json")));
    }

    [Fact]
    public void FromDirectory_adds_the_missing_trailing_slash_to_the_base()
    {
        var source = MapSchemaSource.FromDirectory(Remotes, new Uri("http://localhost:1234"));

        Assert.NotNull(source.Load(new Uri("http://localhost:1234/integer.json")));
    }

    [Fact]
    public void FromDirectory_of_a_missing_folder_is_a_directory_not_found_error()
    {
        Assert.Throws<DirectoryNotFoundException>(() =>
            MapSchemaSource.FromDirectory(Path.Combine(Remotes, "no-such-folder"), new Uri("http://localhost:1234/")));
    }

    [Fact]
    public void The_resolver_loads_a_remote_through_a_map_source()
    {
        var resolver = new SchemaResolver([MapSchemaSource.FromDirectory(Remotes, new Uri("http://localhost:1234/"))]);

        SchemaDocument document = resolver.Load(new Uri("http://localhost:1234/integer.json"));

        Assert.True(document.Root.TryGetMember("type", out Instance? type));
        Assert.Equal("integer", type?.String);
    }
}
