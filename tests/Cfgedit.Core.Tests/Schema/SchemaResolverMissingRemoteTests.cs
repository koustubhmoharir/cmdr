using Cfgedit.Core.Schema;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The resolver's record of remote documents that no source has: an http or https document asked for at load, for an XSD's text, or as a probe is
/// recorded once, in the order first asked; a file that is missing is not recorded; a document that a source has is not recorded.
/// </summary>
public sealed class SchemaResolverMissingRemoteTests
{
    private static MapSchemaSource Map(params (string Uri, string Text)[] documents) =>
        new(documents.ToDictionary(document => document.Uri, document => document.Text));

    [Fact]
    public void A_remote_document_that_no_source_has_is_recorded_once_however_often_it_is_asked_for()
    {
        var resolver = new SchemaResolver([Map()]);
        var uri = new Uri("https://example.test/missing.json");

        Assert.Throws<CfgeditException>(() => resolver.Load(uri));
        Assert.Throws<CfgeditException>(() => resolver.Load(new Uri("https://example.test/missing.json#frag")));
        Assert.Null(resolver.TryLoad(uri));
        Assert.Throws<CfgeditException>(() => resolver.LoadText(uri));

        Uri recorded = Assert.Single(resolver.MissingRemote);
        Assert.Equal("https://example.test/missing.json", recorded.AbsoluteUri);
    }

    [Fact]
    public void The_order_of_the_missing_documents_is_the_order_first_asked()
    {
        var resolver = new SchemaResolver([Map(("https://example.test/a.json", "{}"))]);

        resolver.TryLoad(new Uri("https://example.test/c.json"));
        resolver.TryLoad(new Uri("https://example.test/a.json"));
        resolver.TryLoad(new Uri("http://example.test/b.json"));

        Assert.Equal(
            new[] { "https://example.test/c.json", "http://example.test/b.json" },
            resolver.MissingRemote.Select(uri => uri.AbsoluteUri));
    }

    [Fact]
    public void A_file_that_is_missing_is_not_a_missing_remote_document()
    {
        var resolver = new SchemaResolver([new FileSchemaSource()]);
        string path = Path.Combine(Path.GetTempPath(), $"cfgedit-missing-{Guid.NewGuid():N}.json");

        Assert.Null(resolver.TryLoad(new Uri(path)));

        Assert.Empty(resolver.MissingRemote);
    }

    [Fact]
    public void A_remote_document_that_a_source_has_is_not_recorded()
    {
        var resolver = new SchemaResolver([Map(("https://example.test/here.json", "{}"))]);

        resolver.Load(new Uri("https://example.test/here.json"));

        Assert.Empty(resolver.MissingRemote);
    }

    [Fact]
    public void The_embedded_remote_documents_are_never_missing()
    {
        var resolver = new SchemaResolver([new EmbeddedSchemaSource()]);

        resolver.Load(new Uri("https://json-schema.org/draft/2020-12/schema"));

        Assert.Empty(resolver.MissingRemote);
    }
}
