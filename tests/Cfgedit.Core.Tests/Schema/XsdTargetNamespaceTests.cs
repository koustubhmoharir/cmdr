using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The target namespaces of an XSD: one per location, in load order (null for no namespace), the first one that the document's schema reports,
/// and the namespace of a picked schema read without changing the session. Included schemas are not listed.
/// </summary>
public sealed class XsdTargetNamespaceTests : IDisposable
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";

    private readonly XsdFolder _files = new();

    /// <inheritdoc/>
    public void Dispose() => _files.Dispose();

    private void WriteNamespaced(string name, string ns) => _files.Write(name, $"""
        <xs:schema xmlns:xs="{Xs}" targetNamespace="{ns}" xmlns="{ns}" elementFormDefault="qualified">
          <xs:element name="root" type="xs:string"/>
        </xs:schema>
        """);

    [Fact]
    public void A_location_list_gives_each_schemas_target_namespace_in_load_order_and_null_for_none()
    {
        WriteNamespaced("a.xsd", "urn:a");
        _files.Write("plain.xsd", XsdTestSupport.ConfigSchema);

        XsdSchemaSet set = XsdSchemaSet.Load(
            [("urn:a", _files.Uri("a.xsd")), (string.Empty, _files.Uri("plain.xsd"))],
            XsdFolder.Resolver());

        Assert.Equal(["urn:a", null], set.TargetNamespaces);
    }

    [Fact]
    public void An_included_schema_is_not_listed_among_the_locations()
    {
        _files.Write("parts.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" targetNamespace="urn:main" xmlns="urn:main" elementFormDefault="qualified">
              <xs:element name="part" type="xs:string"/>
            </xs:schema>
            """);
        _files.Write("main.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" targetNamespace="urn:main" xmlns="urn:main" elementFormDefault="qualified">
              <xs:include schemaLocation="parts.xsd"/>
              <xs:element name="root" type="xs:string"/>
            </xs:schema>
            """);

        XsdSchemaSet set = XsdSchemaSet.Load([("urn:main", _files.Uri("main.xsd"))], XsdFolder.Resolver());

        Assert.Equal(["urn:main"], set.TargetNamespaces);
    }

    [Fact]
    public void The_document_schema_reports_the_first_locations_namespace_and_null_for_no_namespace()
    {
        WriteNamespaced("main.xsd", "urn:main");
        _files.Write("plain.xsd", XsdTestSupport.ConfigSchema);

        DocumentSchema namespaced = DocumentSchema.Load(
            new SchemaChoice(_files.Uri("main.xsd"), SchemaOrigin.UserPick, null, null), XsdFolder.Resolver(), XsdTestSupport.Xml);
        DocumentSchema plain = DocumentSchema.Load(
            new SchemaChoice(_files.Uri("plain.xsd"), SchemaOrigin.UserPick, null, null), XsdFolder.Resolver(), XsdTestSupport.Xml);

        Assert.Equal("urn:main", namespaced.TargetNamespace);
        Assert.Null(plain.TargetNamespace);
    }

    [Fact]
    public void A_JSON_Schema_and_a_schema_that_is_not_loaded_have_no_target_namespace()
    {
        Uri json = new("https://example.test/app.schema.json");
        var resolver = new SchemaResolver([new MapSchemaSource(new Dictionary<string, string> { [json.AbsoluteUri] = "{\"type\":\"object\"}" })]);

        DocumentSchema jsonSchema = DocumentSchema.Load(
            new SchemaChoice(json, SchemaOrigin.UserPick, null, null), resolver, XsdTestSupport.Json);
        DocumentSchema none = DocumentSchema.Load(new SchemaChoice(null, SchemaOrigin.None, null, null), resolver, XsdTestSupport.Xml);

        Assert.Equal(DocumentSchemaState.Ready, jsonSchema.State);
        Assert.Null(jsonSchema.TargetNamespace);
        Assert.Null(none.TargetNamespace);
    }

    [Fact]
    public void The_session_reports_the_current_schemas_namespace_after_an_update_and_none_before()
    {
        WriteNamespaced("main.xsd", "urn:main");
        string documentPath = Path.Combine(_files.Folder, "config.xml");
        ConfigDocument document = ModelTestSupport.Parse(
            "<root xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:schemaLocation=\"urn:main main.xsd\"/>",
            XsdTestSupport.Xml);
        var session = new SchemaSession(new SchemaOptions(), CfgeditSettings.Defaults());

        Assert.Null(session.SchemaTargetNamespace);
        session.Update(documentPath, document);

        Assert.Equal("urn:main", session.SchemaTargetNamespace);
    }

    [Fact]
    public void A_picked_schemas_namespace_is_read_without_changing_the_session()
    {
        WriteNamespaced("picked.xsd", "urn:picked");
        var session = new SchemaSession(new SchemaOptions(), CfgeditSettings.Defaults());

        string? picked = session.PickedSchemaTargetNamespace(_files.Uri("picked.xsd"), XsdTestSupport.Xml);

        Assert.Equal("urn:picked", picked);
        Assert.Null(session.SchemaUri);
        Assert.Null(session.SchemaTargetNamespace);
        Assert.Equal(DocumentSchemaState.None, session.State);
    }
}
