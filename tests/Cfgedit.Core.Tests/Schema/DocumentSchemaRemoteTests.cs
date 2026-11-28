using System.Text;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// A schema whose root or a referenced document is a remote URI that is not in the cache: the schema is Unavailable, with the missing URIs listed, both
/// when it is loaded and when a <c>$ref</c> or an XSD import is found missing while the schema is checked. A cached document is served, so the schema
/// is Ready. Each test uses its own cache folder under the temporary folder.
/// </summary>
public sealed class DocumentSchemaRemoteTests : IDisposable
{
    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static readonly IConfigFormat Xml = Formats.FromName("xml")!;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-remote-schema-{Guid.NewGuid():N}");

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private SchemaCache Cache => new(_folder);

    private SchemaResolver Resolver() => new([new CachedSchemaSource(Cache), new EmbeddedSchemaSource()]);

    private void Cached(string uri, string text)
    {
        Assert.Null(Cache.Write(new Uri(uri), Encoding.UTF8.GetBytes(text), null, null));
    }

    [Fact]
    public void A_root_that_is_not_in_the_cache_is_unavailable_with_its_uri()
    {
        DocumentSchema schema = DocumentSchema.Load(new SchemaChoice(new Uri("https://example.test/root.json"), SchemaOrigin.File, null, null), Resolver());

        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Equal("not in the cache", schema.Message);
        Assert.Equal(new[] { "https://example.test/root.json" }, schema.MissingRemote.Select(uri => uri.AbsoluteUri));
        Assert.Null(schema.Failure);
    }

    [Fact]
    public void A_cached_root_with_a_remote_ref_that_is_not_in_the_cache_is_unavailable_when_checked_and_never_failed()
    {
        Cached("https://example.test/root.json", "{ \"properties\": { \"a\": { \"$ref\": \"https://example.test/missing.json\" } } }");
        DocumentSchema schema = DocumentSchema.Load(new SchemaChoice(new Uri("https://example.test/root.json"), SchemaOrigin.File, null, null), Resolver());
        Assert.Equal(DocumentSchemaState.Ready, schema.State);

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{\"a\": 1}", StrictJson));

        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Equal("not in the cache", schema.Message);
        Assert.Equal(new[] { "https://example.test/missing.json" }, schema.MissingRemote.Select(uri => uri.AbsoluteUri));
        Assert.Null(schema.Failure);
        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);

        // Checked again, it stays Unavailable and is not checked.
        SchemaValidation again = schema.Validate(ModelTestSupport.Parse("{}", StrictJson));
        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Null(again.Failure);
        Assert.Empty(again.Diagnostics);
    }

    [Fact]
    public void A_cached_root_with_a_remote_ref_that_is_cached_validates()
    {
        Cached("https://example.test/root.json", "{ \"properties\": { \"a\": { \"$ref\": \"https://example.test/part.json\" } } }");
        Cached("https://example.test/part.json", "{ \"type\": \"string\" }");
        DocumentSchema schema = DocumentSchema.Load(new SchemaChoice(new Uri("https://example.test/root.json"), SchemaOrigin.File, null, null), Resolver());

        SchemaValidation validation = schema.Validate(ModelTestSupport.Parse("{\"a\": 1}", StrictJson));

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Null(schema.Message);
        Assert.Empty(schema.MissingRemote);
        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal("expected string, found number 1", diagnostic.Message);
    }

    [Fact]
    public void An_xsd_that_imports_a_remote_schema_that_is_not_cached_is_unavailable_with_its_location()
    {
        const string imported = "https://example.test/other.xsd";
        string xsd = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"urn:app\" xmlns:o=\"urn:other\">"
            + $"<xs:import namespace=\"urn:other\" schemaLocation=\"{imported}\"/>"
            + "<xs:element name=\"root\" type=\"xs:string\"/>"
            + "</xs:schema>";
        Cached("https://example.test/app.xsd", xsd);

        DocumentSchema schema = DocumentSchema.Load(
            new SchemaChoice(new Uri("https://example.test/app.xsd"), SchemaOrigin.File, null, null),
            Resolver(),
            Xml);

        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Equal("not in the cache", schema.Message);
        Assert.Equal(new[] { imported }, schema.MissingRemote.Select(uri => uri.AbsoluteUri));
        Assert.Null(schema.Failure);
    }

    [Fact]
    public void Every_missing_remote_location_of_an_xsd_is_listed()
    {
        var choice = new SchemaChoice(
            new Uri("https://example.test/a.xsd"),
            SchemaOrigin.CommandLine,
            null,
            null,
            [(null, new Uri("https://example.test/a.xsd")), (null, new Uri("https://example.test/b.xsd"))]);

        DocumentSchema schema = DocumentSchema.Load(choice, Resolver(), Xml);

        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Equal(
            new[] { "https://example.test/a.xsd", "https://example.test/b.xsd" },
            schema.MissingRemote.Select(uri => uri.AbsoluteUri));
    }
}
