using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The schema of an XML file: the <c>xsi</c> attributes of its root element (both forms, several pairs, any prefix bound to the XSI namespace), and the
/// catalogs' <c>xmlNamespace</c>, which matches the root element's namespace.
/// </summary>
public sealed class XmlAssociationTests : IDisposable
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly IConfigFormat Xml = Formats.FromName("xml")!;

    private readonly XsdFolder _files = new();

    /// <inheritdoc/>
    public void Dispose() => _files.Dispose();

    private string DocumentPath => Path.Combine(_files.Folder, "config.xml");

    private static ConfigDocument Doc(string text) => ModelTestSupport.Parse(text, Xml);

    private static SchemaCatalog? NoCatalogs(Uri uri) => null;

    [Fact]
    public void The_no_namespace_location_of_xsi_gives_one_location_with_the_empty_namespace()
    {
        var doc = Doc($"<config xmlns:xsi=\"{Xsi}\" xsi:noNamespaceSchemaLocation=\"config.xsd\"/>");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, doc, new SchemaOptions(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.File, choice.Origin);
        Assert.Equal(Path.Combine(_files.Folder, "config.xsd"), choice.Uri!.LocalPath);
        Assert.Equal("config", choice.Name);
        Assert.Null(choice.Problem);
        (string? ns, Uri location) = Assert.Single(choice.Locations!);
        Assert.Equal(string.Empty, ns);
        Assert.Equal(choice.Uri, location);
    }

    [Fact]
    public void Several_schemaLocation_pairs_under_another_prefix_give_one_location_each_in_order()
    {
        var doc = Doc(
            $"<x:config xmlns:x=\"{Xsi}\" x:schemaLocation=\"urn:a a.xsd\n   urn:b  sub/b.xsd\"/>");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, doc, new SchemaOptions(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(new Uri(Path.Combine(_files.Folder, "a.xsd")), choice.Uri);
        Assert.Equal(
            new (string?, string)[] { ("urn:a", Path.Combine(_files.Folder, "a.xsd")), ("urn:b", Path.Combine(_files.Folder, "sub", "b.xsd")) },
            choice.Locations!.Select(item => (item.Namespace, item.Location.LocalPath)).ToArray());
    }

    [Fact]
    public void Both_forms_give_the_pairs_first_and_then_the_no_namespace_location()
    {
        var doc = Doc(
            $"<config xmlns:xsi=\"{Xsi}\" xsi:noNamespaceSchemaLocation=\"plain.xsd\" xsi:schemaLocation=\"urn:a a.xsd\"/>");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, doc, new SchemaOptions(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(
            new[] { "urn:a", string.Empty },
            choice.Locations!.Select(item => item.Namespace).ToArray());
    }

    [Fact]
    public void An_odd_schemaLocation_value_is_a_problem_and_its_complete_pairs_are_kept()
    {
        var doc = Doc($"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:a a.xsd urn:b\"/>");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, doc, new SchemaOptions(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal("xsi:schemaLocation has a namespace with no location: 'urn:b'", choice.Problem);
        Assert.Equal(new[] { "urn:a" }, choice.Locations!.Select(item => item.Namespace).ToArray());
    }

    [Fact]
    public void Attributes_that_are_not_in_the_XSI_namespace_are_not_references()
    {
        var doc = Doc("<config xmlns:other=\"urn:other\" other:noNamespaceSchemaLocation=\"config.xsd\"/>");

        SchemaChoice choice = SchemaAssociation.Choose(DocumentPath, doc, new SchemaOptions(), CfgeditSettings.Defaults(), NoCatalogs);

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
    }

    [Fact]
    public void The_reference_of_an_XML_document_is_the_first_location_on_the_root_element()
    {
        var doc = Doc($"<x:config xmlns:x=\"{Xsi}\" x:schemaLocation=\"urn:a a.xsd\"/>");

        FoundReference? found = SchemaReference.Find(doc);

        Assert.NotNull(found);
        Assert.Equal("a.xsd", found.Text);
        Assert.Equal(doc.Root.Children.Single().Path, found.Node);
    }

    [Fact]
    public void A_catalog_entry_with_the_root_element_namespace_gives_its_schema_for_the_namespace()
    {
        string catalogPath = _files.Write("catalog.json", """{ "schemas": [ { "name": "Config", "fileMatch": ["nomatch.xml"], "url": "config.xsd", "xmlNamespace": "urn:config" } ] }""");
        SchemaResolver resolver = XsdFolder.Resolver();
        CfgeditSettings settings = Settings(catalogPath);

        SchemaChoice choice = SchemaAssociation.Choose(
            DocumentPath, Doc("<cfg:config xmlns:cfg=\"urn:config\"/>"), new SchemaOptions(), settings, uri => SchemaCatalog.Parse(resolver.Load(uri)));

        Assert.Equal(SchemaOrigin.Catalog, choice.Origin);
        Assert.Equal("Config", choice.Name);
        Assert.Equal(Path.Combine(_files.Folder, "config.xsd"), choice.Uri!.LocalPath);
        (string? ns, _) = Assert.Single(choice.Locations!);
        Assert.Equal("urn:config", ns);
    }

    [Fact]
    public void A_catalog_entry_for_another_namespace_does_not_match_and_the_file_has_no_schema()
    {
        string catalogPath = _files.Write("catalog.json", """{ "schemas": [ { "name": "Config", "fileMatch": ["nomatch.xml"], "url": "config.xsd", "xmlNamespace": "urn:config" } ] }""");
        SchemaResolver resolver = XsdFolder.Resolver();

        SchemaChoice choice = SchemaAssociation.Choose(
            DocumentPath, Doc("<config xmlns=\"urn:other\"/>"), new SchemaOptions(), Settings(catalogPath), uri => SchemaCatalog.Parse(resolver.Load(uri)));

        Assert.Equal(SchemaOrigin.None, choice.Origin);
        Assert.Null(choice.Uri);
    }

    [Fact]
    public void The_schemaLocation_of_the_file_wins_over_a_catalog_entry_for_its_namespace()
    {
        string catalogPath = _files.Write("catalog.json", """{ "schemas": [ { "name": "Config", "fileMatch": ["nomatch.xml"], "url": "config.xsd", "xmlNamespace": "urn:config" } ] }""");
        SchemaResolver resolver = XsdFolder.Resolver();
        var doc = Doc($"<config xmlns=\"urn:config\" xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:config other.xsd\"/>");

        SchemaChoice choice = SchemaAssociation.Choose(
            DocumentPath, doc, new SchemaOptions(), Settings(catalogPath), uri => SchemaCatalog.Parse(resolver.Load(uri)));

        Assert.Equal(SchemaOrigin.File, choice.Origin);
        Assert.Equal(Path.Combine(_files.Folder, "other.xsd"), choice.Uri!.LocalPath);
    }

    private CfgeditSettings Settings(string catalogPath)
    {
        string settingsPath = _files.Write("settings.json", "{ \"catalogs\": [ " + JsonSerializer.Serialize(catalogPath) + " ] }");
        return CfgeditSettings.Load(settingsPath);
    }
}
