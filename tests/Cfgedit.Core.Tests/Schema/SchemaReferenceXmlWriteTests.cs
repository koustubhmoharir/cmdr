using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The edit that writes an XML document's schema reference on its root element (<see cref="SchemaReference.Write"/>): the no-namespace form, the
/// <c>schemaLocation</c> pair form, the reused prefix, the <c>xmlns:xsi</c> that is added when missing, the replaced and appended pairs, and the
/// layout of the planner for files with CRLF and attributes on several lines. The results are written out as text.
/// </summary>
public sealed class SchemaReferenceXmlWriteTests
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly IConfigFormat Xml = Formats.FromName("xml")!;

    private static string Write(string text, string reference, string? targetNamespace)
    {
        ConfigDocument document = ModelTestSupport.Parse(text, Xml);
        EditOp op = SchemaReference.Write(document, reference, targetNamespace)!;
        return document.Apply(op).Document.Source.Text;
    }

    [Fact]
    public void A_schema_with_no_namespace_adds_xmlns_xsi_and_the_no_namespace_location_after_the_attributes()
    {
        Assert.Equal(
            $"<config port=\"1\" xmlns:xsi=\"{Xsi}\" xsi:noNamespaceSchemaLocation=\"s.xsd\"/>",
            Write("<config port=\"1\"/>", "s.xsd", null));
    }

    [Fact]
    public void An_element_with_no_attributes_gets_both_attributes_in_order()
    {
        Assert.Equal(
            $"<config xmlns:xsi=\"{Xsi}\" xsi:noNamespaceSchemaLocation=\"s.xsd\"/>",
            Write("<config/>", "s.xsd", string.Empty));
    }

    [Fact]
    public void A_schema_with_a_namespace_adds_a_schemaLocation_pair_for_it()
    {
        Assert.Equal(
            $"<c:config xmlns:c=\"urn:c\" xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:c c.xsd\"/>",
            Write("<c:config xmlns:c=\"urn:c\"/>", "c.xsd", "urn:c"));
    }

    [Fact]
    public void An_existing_xsi_prefix_is_reused_and_its_no_namespace_location_is_replaced()
    {
        Assert.Equal(
            $"<config xmlns:x=\"{Xsi}\" x:noNamespaceSchemaLocation=\"new.xsd\"/>",
            Write($"<config xmlns:x=\"{Xsi}\" x:noNamespaceSchemaLocation=\"old.xsd\"/>", "new.xsd", null));
    }

    [Fact]
    public void An_existing_pair_for_the_namespace_has_its_location_replaced_and_the_others_kept()
    {
        Assert.Equal(
            $"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:a a2.xsd urn:b b.xsd\"/>",
            Write($"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:a a.xsd urn:b b.xsd\"/>", "a2.xsd", "urn:a"));
    }

    [Fact]
    public void A_pair_for_a_namespace_that_is_not_there_is_appended_to_the_pairs()
    {
        Assert.Equal(
            $"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:b b.xsd urn:a a.xsd\"/>",
            Write($"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:b b.xsd\"/>", "a.xsd", "urn:a"));
    }

    [Fact]
    public void A_pair_is_appended_to_a_schemaLocation_that_ends_in_white_space_without_a_second_space()
    {
        Assert.Equal(
            $"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:b b.xsd urn:a a.xsd\"/>",
            Write($"<config xmlns:xsi=\"{Xsi}\" xsi:schemaLocation=\"urn:b b.xsd \"/>", "a.xsd", "urn:a"));
    }

    [Fact]
    public void A_reference_is_written_to_a_CRLF_file_with_the_attribute_on_the_line_of_the_last_attribute()
    {
        string text = "<config\r\n  port=\"1\"\r\n  name=\"x\"/>\r\n";

        Assert.Equal(
            $"<config\r\n  port=\"1\"\r\n  name=\"x\"\r\n  xmlns:xsi=\"{Xsi}\"\r\n  xsi:noNamespaceSchemaLocation=\"s.xsd\"/>\r\n",
            Write(text, "s.xsd", null));
    }

    [Fact]
    public void A_reference_is_written_to_an_element_whose_attributes_are_on_several_lines_with_the_same_layout()
    {
        string text = "<c:config\n    xmlns:c=\"urn:c\"\n    version=\"2\">\n</c:config>\n";

        Assert.Equal(
            $"<c:config\n    xmlns:c=\"urn:c\"\n    version=\"2\"\n    xmlns:xsi=\"{Xsi}\"\n    xsi:schemaLocation=\"urn:c c.xsd\">\n</c:config>\n",
            Write(text, "c.xsd", "urn:c"));
    }

    [Fact]
    public void A_prefix_bound_to_another_namespace_cannot_take_xmlns_xsi_and_is_refused()
    {
        var document = ModelTestSupport.Parse($"<config xmlns:xsi=\"urn:other\"/>", Xml);

        CfgeditException ex = Assert.Throws<CfgeditException>(() => SchemaReference.Write(document, "s.xsd", null));

        Assert.Equal("the prefix xsi is bound to another namespace, so the schema reference cannot be written", ex.Message);
    }

    [Fact]
    public void The_written_reference_is_found_again_by_the_association_rules()
    {
        string written = Write("<config/>", "s.xsd", null);
        var document = ModelTestSupport.Parse(written, Xml);

        (IReadOnlyList<XmlLocationReference> locations, IReadOnlyList<string> problems) = SchemaReference.XmlLocations(document);

        XmlLocationReference location = Assert.Single(locations);
        Assert.Equal(string.Empty, location.Namespace);
        Assert.Equal("s.xsd", location.Text);
        Assert.Empty(problems);
    }
}
