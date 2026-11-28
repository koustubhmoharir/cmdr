using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// Schema validation of an XML document: each .NET validation event is placed on the node and part it is about. The placed part, the line and
/// column of the placed diagnostic, and the message are asserted for each case. The expected nodes are written as paths.
/// </summary>
public sealed class XsdValidationTests : IDisposable
{
    private readonly XsdFolder _files = new();
    private DocumentSchema? _schema;

    /// <inheritdoc/>
    public void Dispose() => _files.Dispose();

    // The config schema, loaded once per test.
    private DocumentSchema Schema()
    {
        if (_schema is null)
        {
            Uri uri = _files.Uri("config.xsd");
            _files.Write("config.xsd", XsdTestSupport.ConfigSchema);
            _schema = DocumentSchema.Load(new SchemaChoice(uri, SchemaOrigin.UserPick, null, null), XsdFolder.Resolver(), XsdTestSupport.Xml);
        }

        Assert.Equal(DocumentSchemaState.Ready, _schema.State);
        return _schema;
    }

    private static NodePath Path(params string[] elements)
    {
        return EditTestSupport.At(elements.Select(name => EditTestSupport.Element(name)).ToArray());
    }

    private SchemaValidation Check(string text, out ConfigDocument document)
    {
        document = ModelTestSupport.Parse(text, XsdTestSupport.Xml);
        return Schema().Validate(document);
    }

    [Fact]
    public void An_invalid_attribute_value_is_placed_on_the_attribute_value()
    {
        SchemaValidation validation = Check("<config>\n  <server port=\"70000\"/>\n</config>", out ConfigDocument document);

        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal(Path("config", "server"), diagnostic.Node);
        Assert.Equal(PartKind.AttributeValue, diagnostic.Part);
        Assert.Equal(0, diagnostic.AttributeIndex);
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal((2, 17), SchemaValidation.PositionOf(document, diagnostic));
        Assert.Equal(
            "The 'port' attribute is invalid - The value '70000' is invalid according to its datatype 'Int' - The MaxInclusive constraint failed",
            diagnostic.Message);
    }

    [Fact]
    public void A_missing_required_attribute_is_placed_on_the_element_name()
    {
        SchemaValidation validation = Check("<config>\n  <server/>\n</config>", out ConfigDocument document);

        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal(Path("config", "server"), diagnostic.Node);
        Assert.Equal(PartKind.ElementName, diagnostic.Part);
        Assert.Equal(-1, diagnostic.AttributeIndex);
        Assert.Equal((2, 4), SchemaValidation.PositionOf(document, diagnostic));
        Assert.Equal("The required attribute 'port' is missing", diagnostic.Message);
    }

    [Fact]
    public void An_unexpected_child_element_is_placed_on_that_child()
    {
        SchemaValidation validation = Check("<config>\n  <server port=\"1\"/>\n  <bogus/>\n</config>", out ConfigDocument document);

        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal(Path("config", "bogus"), diagnostic.Node);
        Assert.Equal(PartKind.ElementName, diagnostic.Part);
        Assert.Equal((3, 4), SchemaValidation.PositionOf(document, diagnostic));
        Assert.Equal(
            "The element 'config' has invalid child element 'bogus'. List of possible elements expected: 'name, count, extra'",
            diagnostic.Message);
    }

    [Fact]
    public void Incomplete_content_is_placed_where_the_reader_reports_it_on_the_parent()
    {
        SchemaValidation validation = Check("<config>\n</config>", out ConfigDocument document);

        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal(Path("config"), diagnostic.Node);
        Assert.Equal(PartKind.EndName, diagnostic.Part);
        Assert.Equal((2, 3), SchemaValidation.PositionOf(document, diagnostic));
        Assert.Equal("The element 'config' has incomplete content. List of possible elements expected: 'server'", diagnostic.Message);
    }

    [Fact]
    public void An_invalid_text_of_a_text_only_element_is_placed_on_its_text()
    {
        SchemaValidation validation = Check("<config>\n  <server port=\"1\"/>\n  <count>abc</count>\n</config>", out ConfigDocument document);

        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal(Path("config", "count"), diagnostic.Node);
        Assert.Equal(PartKind.Text, diagnostic.Part);
        Assert.Equal((3, 10), SchemaValidation.PositionOf(document, diagnostic));
        Assert.Equal(SchemaSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "The 'count' element is invalid - The value 'abc' is invalid according to its datatype 'http://www.w3.org/2001/XMLSchema:int' - The string 'abc' is not a valid Int32 value",
            diagnostic.Message);
    }

    [Fact]
    public void Undeclared_content_under_a_lax_wildcard_is_a_warning_on_the_undeclared_element()
    {
        SchemaValidation validation = Check("<config>\n  <server port=\"1\"/>\n  <extra>\n    <unknown/>\n  </extra>\n</config>", out ConfigDocument document);

        SchemaDiagnostic diagnostic = Assert.Single(validation.Diagnostics);
        Assert.Equal(SchemaSeverity.Warning, diagnostic.Severity);
        Assert.Equal(Path("config", "extra", "unknown"), diagnostic.Node);
        Assert.Equal(PartKind.ElementName, diagnostic.Part);
        Assert.Equal((4, 6), SchemaValidation.PositionOf(document, diagnostic));
        Assert.Equal("Could not find schema information for the element 'unknown'", diagnostic.Message);
    }

    [Fact]
    public void Diagnostics_come_in_document_order_and_errors_come_before_warnings_at_one_place()
    {
        SchemaValidation validation = Check(
            "<config>\n  <server port=\"70000\"/>\n  <count>abc</count>\n  <extra>\n    <unknown/>\n  </extra>\n</config>",
            out ConfigDocument document);

        Assert.Equal(3, validation.Diagnostics.Count);
        Assert.Equal(
            new[] { (2, 17), (3, 10), (5, 6) },
            validation.Diagnostics.Select(item => SchemaValidation.PositionOf(document, item)).ToArray());
        Assert.Equal(
            new[] { SchemaSeverity.Error, SchemaSeverity.Error, SchemaSeverity.Warning },
            validation.Diagnostics.Select(item => item.Severity).ToArray());
    }

    [Fact]
    public void A_valid_document_has_no_diagnostics()
    {
        SchemaValidation validation = Check("<config>\n  <server port=\"8080\"/>\n  <name>x</name>\n  <count>3</count>\n</config>", out _);

        Assert.Empty(validation.Diagnostics);
        Assert.Null(validation.Failure);
    }

}
