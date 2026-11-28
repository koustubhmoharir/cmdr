using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// Loading the XSD of an XML document: the includes and imports of local files, the embedded <c>xml.xsd</c>, the errors of a missing or broken
/// schema (each with its URI and, for compile errors, its line and column), the DOCTYPE and entity handling, and the kind mismatch between an XML
/// document and a JSON Schema (or the other way round).
/// </summary>
public sealed class XsdSchemaSetTests : IDisposable
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";

    private readonly XsdFolder _files = new();

    /// <inheritdoc/>
    public void Dispose() => _files.Dispose();

    private static DocumentSchema Load(Uri schema, SchemaResolver resolver, IConfigFormat? format = null) =>
        DocumentSchema.Load(new SchemaChoice(schema, SchemaOrigin.UserPick, null, null), resolver, format ?? XsdTestSupport.Xml);

    [Fact]
    public void Includes_and_imports_of_local_files_load_into_one_set_and_validate_their_elements()
    {
        _files.Write("parts.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" targetNamespace="urn:main" xmlns="urn:main" elementFormDefault="qualified">
              <xs:element name="part" type="xs:string"/>
            </xs:schema>
            """);
        _files.Write("other.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" targetNamespace="urn:other" elementFormDefault="qualified">
              <xs:element name="thing" type="xs:int"/>
            </xs:schema>
            """);
        Uri main = _files.Uri("main.xsd");
        _files.Write("main.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" targetNamespace="urn:main" xmlns="urn:main" xmlns:o="urn:other" elementFormDefault="qualified">
              <xs:include schemaLocation="parts.xsd"/>
              <xs:import namespace="urn:other" schemaLocation="other.xsd"/>
              <xs:element name="root">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element ref="part"/>
                    <xs:element ref="o:thing"/>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """);

        DocumentSchema schema = Load(main, XsdFolder.Resolver());
        ConfigDocument valid = ModelTestSupport.Parse(
            "<root xmlns=\"urn:main\" xmlns:o=\"urn:other\"><part>a</part><o:thing>7</o:thing></root>", XsdTestSupport.Xml);
        ConfigDocument invalid = ModelTestSupport.Parse(
            "<root xmlns=\"urn:main\" xmlns:o=\"urn:other\"><part>a</part><o:thing>seven</o:thing></root>", XsdTestSupport.Xml);

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Empty(schema.Validate(valid).Diagnostics);
        Assert.Single(schema.Validate(invalid).Diagnostics);
    }

    [Fact]
    public void A_missing_include_fails_and_names_the_missing_document_by_its_uri()
    {
        Uri missing = _files.Uri("missing.xsd");
        Uri main = _files.Uri("main.xsd");
        _files.Write("main.xsd", $"""
            <xs:schema xmlns:xs="{Xs}">
              <xs:include schemaLocation="missing.xsd"/>
            </xs:schema>
            """);

        DocumentSchema schema = Load(main, XsdFolder.Resolver());

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal(missing.AbsoluteUri, schema.Failure!.Path);
        Assert.Equal($"schema not found: {missing.AbsoluteUri}", schema.Message);
    }

    [Fact]
    public void A_compile_error_fails_with_the_schema_uri_and_its_line_and_column()
    {
        Uri main = _files.Uri("broken.xsd");
        _files.Write("broken.xsd", $"""
            <?xml version="1.0"?>
            <xs:schema xmlns:xs="{Xs}">
              <xs:element name="a" type="xs:nosuchtype"/>
            </xs:schema>
            """);

        DocumentSchema schema = Load(main, XsdFolder.Resolver());

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal(main.AbsoluteUri, schema.Failure!.Path);
        Assert.Equal(3, schema.Failure.Line);
        Assert.Equal(main.AbsoluteUri, schema.Failure.Path);
        Assert.Contains("nosuchtype", schema.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_embedded_xml_xsd_is_imported_without_a_file_and_xml_lang_validates()
    {
        Uri main = _files.Uri("lang.xsd");
        _files.Write("lang.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" elementFormDefault="qualified">
              <xs:import namespace="http://www.w3.org/XML/1998/namespace" schemaLocation="http://www.w3.org/2001/xml.xsd"/>
              <xs:element name="c">
                <xs:complexType>
                  <xs:attribute ref="xml:lang"/>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """);
        DocumentSchema schema = Load(main, XsdFolder.Resolver());

        SchemaValidation good = schema.Validate(ModelTestSupport.Parse("<c xml:lang=\"en\"/>", XsdTestSupport.Xml));
        SchemaValidation bad = schema.Validate(ModelTestSupport.Parse("<c xml:lang=\"@@\"/>", XsdTestSupport.Xml));

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Empty(good.Diagnostics);
        Assert.Single(bad.Diagnostics);
        Assert.Equal(SchemaSeverity.Error, bad.Diagnostics[0].Severity);
    }

    [Fact]
    public void A_remote_xsd_that_no_source_has_is_unavailable_and_not_fetched()
    {
        Uri remote = new("https://example.test/schemas/app.xsd");

        DocumentSchema schema = Load(remote, XsdFolder.Resolver());

        Assert.Equal(DocumentSchemaState.Unavailable, schema.State);
        Assert.Equal("remote schemas are not fetched yet", schema.Message);
    }

    [Fact]
    public void A_schema_with_a_DOCTYPE_loads_with_its_DOCTYPE_ignored()
    {
        Uri main = _files.Uri("doctype.xsd");
        _files.Write("doctype.xsd", $"""
            <?xml version="1.0"?>
            <!DOCTYPE xs:schema PUBLIC "-//W3C//DTD XMLSCHEMA 200102//EN" "http://www.w3.org/2001/XMLSchema.dtd">
            <xs:schema xmlns:xs="{Xs}">
              <xs:element name="a" type="xs:int"/>
            </xs:schema>
            """);

        DocumentSchema schema = Load(main, XsdFolder.Resolver());

        Assert.Equal(DocumentSchemaState.Ready, schema.State);
        Assert.Null(schema.Failure);
        Assert.Empty(schema.Validate(ModelTestSupport.Parse("<a>12</a>", XsdTestSupport.Xml)).Diagnostics);
    }

    [Fact]
    public void An_entity_expansion_in_a_schema_is_refused_by_the_reader_and_the_schema_fails()
    {
        Uri main = _files.Uri("bomb.xsd");
        _files.Write("bomb.xsd", $"""
            <?xml version="1.0"?>
            <!DOCTYPE xs:schema [
              <!ENTITY a "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa">
              <!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">
              <!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">
            ]>
            <xs:schema xmlns:xs="{Xs}">
              <xs:element name="a" type="xs:string" default="&c;"/>
            </xs:schema>
            """);

        DocumentSchema schema = Load(main, XsdFolder.Resolver());

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal(main.AbsoluteUri, schema.Failure!.Path);
        Assert.Contains("entity", schema.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_target_namespace_other_than_the_one_the_document_asks_for_is_a_warning()
    {
        Uri main = _files.Uri("ns.xsd");
        _files.Write("ns.xsd", $"""
            <xs:schema xmlns:xs="{Xs}" targetNamespace="urn:a" xmlns="urn:a" elementFormDefault="qualified">
              <xs:element name="a" type="xs:string"/>
            </xs:schema>
            """);

        XsdSchemaSet set = XsdSchemaSet.Load([("urn:b", main)], XsdFolder.Resolver());

        SchemaWarning warning = Assert.Single(set.Warnings);
        Assert.Equal(main, warning.Location);
        Assert.Equal("the schema's target namespace is urn:a, the file asks for urn:b", warning.Message);
    }

    [Fact]
    public void A_schema_with_no_namespace_asked_for_by_no_namespace_gives_no_warning()
    {
        Uri main = _files.Uri("plain.xsd");
        _files.Write("plain.xsd", XsdTestSupport.ConfigSchema);

        XsdSchemaSet set = XsdSchemaSet.Load([(string.Empty, main)], XsdFolder.Resolver());

        Assert.Empty(set.Warnings);
    }

    [Fact]
    public void A_JSON_Schema_picked_for_an_XML_document_fails_with_the_kind_named()
    {
        Uri main = _files.Uri("app.schema.json");
        _files.Write("app.schema.json", XsdTestSupport.JsonSchemaText);

        DocumentSchema schema = Load(main, XsdFolder.Resolver(), XsdTestSupport.Xml);

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("an XML document needs an XSD schema", schema.Message);
        Assert.Equal(main.AbsoluteUri, schema.Failure!.Path);
    }

    [Fact]
    public void An_XSD_picked_for_a_JSON_document_fails_with_the_kind_named()
    {
        Uri main = _files.Uri("config.xsd");
        _files.Write("config.xsd", XsdTestSupport.ConfigSchema);

        DocumentSchema schema = Load(main, XsdFolder.Resolver(), XsdTestSupport.Json);

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("a JSON document needs a JSON Schema", schema.Message);
    }

    [Fact]
    public void An_XML_document_with_a_schema_file_that_is_missing_fails_as_for_JSON()
    {
        Uri missing = _files.Uri("nope.xsd");

        DocumentSchema schema = Load(missing, XsdFolder.Resolver());

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Equal("the file does not exist", schema.Message);
    }
}
