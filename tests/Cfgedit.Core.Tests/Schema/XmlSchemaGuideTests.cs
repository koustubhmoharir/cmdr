using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// What the XSD says about a place of an XML document: the elements valid at an insert position (with the required ones), the attributes an
/// element may get, the help of an element or attribute, and the skeletons. Every expected value is written out here from the schema text below.
/// </summary>
public sealed class XmlSchemaGuideTests : IDisposable
{
    // A web.config-like schema with no target namespace: a sequence with optional and required children, a choice, an all group, typed
    // attributes (required, defaulted, fixed, enumerated, facet-restricted), an attribute wildcard, a required-child skeleton and documentation.
    private const string ConfigSchema = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
          <xs:simpleType name="portType">
            <xs:annotation><xs:documentation>A port number.</xs:documentation></xs:annotation>
            <xs:restriction base="xs:int">
              <xs:minInclusive value="1"/>
              <xs:maxInclusive value="65535"/>
            </xs:restriction>
          </xs:simpleType>
          <xs:simpleType name="countType">
            <xs:annotation><xs:documentation>How many.</xs:documentation></xs:annotation>
            <xs:restriction base="xs:int">
              <xs:minInclusive value="0"/>
              <xs:maxInclusive value="99"/>
            </xs:restriction>
          </xs:simpleType>
          <xs:element name="config">
            <xs:annotation><xs:documentation>The root of the configuration.</xs:documentation></xs:annotation>
            <xs:complexType>
              <xs:sequence>
                <xs:element name="first" minOccurs="0"/>
                <xs:element name="second"/>
                <xs:element name="third" minOccurs="0" maxOccurs="unbounded"/>
                <xs:element name="fourth"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
          <xs:element name="pick">
            <xs:complexType>
              <xs:choice>
                <xs:element name="alpha"/>
                <xs:element name="beta"/>
                <xs:element name="gamma" minOccurs="0"/>
              </xs:choice>
            </xs:complexType>
          </xs:element>
          <xs:element name="bag">
            <xs:complexType>
              <xs:all>
                <xs:element name="x"/>
                <xs:element name="y" minOccurs="0"/>
                <xs:element name="z"/>
              </xs:all>
            </xs:complexType>
          </xs:element>
          <xs:element name="server">
            <xs:annotation><xs:documentation>The server.</xs:documentation></xs:annotation>
            <xs:complexType>
              <xs:attribute name="port" type="portType" use="required">
                <xs:annotation><xs:documentation>The port to listen on.</xs:documentation></xs:annotation>
              </xs:attribute>
              <xs:attribute name="host" type="xs:string" default="localhost"/>
              <xs:attribute name="mode" use="required">
                <xs:annotation><xs:documentation>The mode.</xs:documentation></xs:annotation>
                <xs:simpleType>
                  <xs:restriction base="xs:string">
                    <xs:enumeration value="fast">
                      <xs:annotation><xs:documentation>Quick one.</xs:documentation></xs:annotation>
                    </xs:enumeration>
                    <xs:enumeration value="slow"/>
                  </xs:restriction>
                </xs:simpleType>
              </xs:attribute>
              <xs:attribute name="kind" type="xs:string" fixed="web"/>
              <xs:attribute name="code">
                <xs:simpleType>
                  <xs:restriction base="xs:string">
                    <xs:minLength value="3"/>
                    <xs:maxLength value="20"/>
                    <xs:pattern value="[a-z]+"/>
                  </xs:restriction>
                </xs:simpleType>
              </xs:attribute>
              <xs:attribute name="version" type="xs:int"/>
            </xs:complexType>
          </xs:element>
          <xs:element name="open">
            <xs:complexType>
              <xs:attribute name="known" type="xs:string"/>
              <xs:anyAttribute processContents="lax"/>
            </xs:complexType>
          </xs:element>
          <xs:element name="worker">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="step" maxOccurs="unbounded">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="inner"/>
                    </xs:sequence>
                    <xs:attribute name="id" use="required"/>
                  </xs:complexType>
                </xs:element>
                <xs:element name="opt" minOccurs="0"/>
              </xs:sequence>
              <xs:attribute name="label" use="required" fixed="fixed-label"/>
              <xs:attribute name="note" type="xs:string" use="required"/>
              <xs:attribute name="scope" use="required">
                <xs:simpleType>
                  <xs:restriction base="xs:string">
                    <xs:enumeration value="alpha"/>
                    <xs:enumeration value="beta"/>
                  </xs:restriction>
                </xs:simpleType>
              </xs:attribute>
              <xs:attribute name="extra" type="xs:string"/>
            </xs:complexType>
          </xs:element>
          <xs:element name="texts">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="label" type="xs:string" default="hello" minOccurs="0"/>
                <xs:element name="count" type="countType"/>
                <xs:element name="memo" minOccurs="0">
                  <xs:annotation>
                    <xs:documentation xml:lang="fr">Texte français.</xs:documentation>
                    <xs:documentation xml:lang="en">  English   text
                      here. </xs:documentation>
                  </xs:annotation>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    // A schema with a target namespace: a substitution group, a reference to an element of another namespace (imported), an xs:any of a third
    // namespace (not ##other, which would overlap the imported element and break the unique particle attribution), and a catalog whose first
    // child is required (and so are its substitution members).
    private const string NamespaceSchema = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:o="urn:other" xmlns="urn:cfg" targetNamespace="urn:cfg" elementFormDefault="qualified">
          <xs:import namespace="urn:other" schemaLocation="other.xsd"/>
          <xs:element name="shape"/>
          <xs:element name="circle" substitutionGroup="shape"/>
          <xs:element name="square" substitutionGroup="shape"/>
          <xs:element name="catalog">
            <xs:complexType>
              <xs:sequence>
                <xs:element ref="shape" maxOccurs="unbounded"/>
                <xs:element ref="o:note" minOccurs="0"/>
                <xs:any namespace="urn:third" processContents="lax" minOccurs="0"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private const string OtherSchema = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:other" elementFormDefault="qualified">
          <xs:element name="note"/>
        </xs:schema>
        """;

    private readonly XsdFolder _files = new();

    public XmlSchemaGuideTests()
    {
        _files.Write("config.xsd", ConfigSchema);
        _files.Write("ns.xsd", NamespaceSchema);
        _files.Write("other.xsd", OtherSchema);
    }

    /// <inheritdoc/>
    public void Dispose() => _files.Dispose();

    // The guide of a document under one of the schema files written above.
    private XmlSchemaGuide Guide(string schemaFile, string documentText, out ConfigDocument document)
    {
        document = ModelTestSupport.Parse(documentText, XsdTestSupport.Xml);
        DocumentSchema schema = DocumentSchema.Load(
            new SchemaChoice(_files.Uri(schemaFile), SchemaOrigin.UserPick, null, null),
            XsdFolder.Resolver(),
            XsdTestSupport.Xml);
        Assert.True(schema.State == DocumentSchemaState.Ready, schema.Message);
        return Assert.IsType<XmlSchemaGuide>(schema.XmlGuide(document));
    }

    private static NodePath Path(params string[] elements) =>
        EditTestSupport.At(elements.Select(name => EditTestSupport.Element(name)).ToArray());

    private static (string Name, bool Required)[] Names(IEnumerable<XmlElementSuggestion> suggestions) =>
        suggestions.Select(item => (item.Name, item.Required)).ToArray();

    // ----- Elements: the sequence, the required rule and the insert positions -----

    [Fact]
    public void At_the_start_of_an_empty_sequence_the_first_element_is_optional_and_the_second_is_required()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config/>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("config"), 0);

        Assert.Equal(new[] { ("first", false), ("second", true) }, Names(elements));
        Assert.Equal(new[] { "occurs 0–1" }, elements[0].Help.Constraints);
        Assert.Empty(elements[1].Help.Constraints);
        Assert.Equal(new[] { "first", "second" }, elements.Select(item => item.LocalName));
        Assert.All(elements, item => Assert.False(item.Wildcard));
    }

    [Fact]
    public void After_a_required_element_the_optional_repeated_third_and_the_required_fourth_follow()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config>\n  <second/>\n</config>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("config"), 1);

        Assert.Equal(new[] { ("third", false), ("fourth", true) }, Names(elements));
        Assert.Equal(new[] { "occurs 0–unbounded" }, elements[0].Help.Constraints);
        Assert.Empty(elements[1].Help.Constraints);
    }

    // The middle of a sequence: the earlier siblings are replayed, so the first and second are no longer expected.
    [Fact]
    public void In_the_middle_of_a_sequence_the_earlier_siblings_are_replayed()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config><second/><third/><fourth/></config>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("config"), 2);

        Assert.Equal(new[] { ("third", false), ("fourth", true) }, Names(elements));
    }

    [Fact]
    public void Before_the_first_child_no_sibling_is_replayed()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config><second/></config>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("config"), 0);

        Assert.Equal(new[] { ("first", false), ("second", true) }, Names(elements));
    }

    [Fact]
    public void After_the_last_element_of_a_sequence_nothing_is_expected()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config><second/><fourth/></config>", out _);

        Assert.Empty(guide.Elements(Path("config"), 2));
        Assert.Equal(new[] { ("third", false), ("fourth", true) }, Names(guide.Elements(Path("config"), 1)));
    }

    [Fact]
    public void An_invalid_sibling_before_the_position_is_left_out_and_the_answers_still_come()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config><bogus/><second/></config>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("config"), 2);

        Assert.Equal(new[] { ("third", false), ("fourth", true) }, Names(elements));
    }

    [Fact]
    public void A_choice_lists_each_alternative_and_marks_the_required_ones_and_nothing_follows_a_chosen_one()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<pick/>", out _);

        Assert.Equal(new[] { ("alpha", true), ("beta", true), ("gamma", false) }, Names(guide.Elements(Path("pick"), 0)));

        XmlSchemaGuide chosen = Guide("config.xsd", "<pick><alpha/></pick>", out _);
        Assert.Empty(chosen.Elements(Path("pick"), 1));
    }

    [Fact]
    public void An_all_group_lists_what_is_left_and_marks_the_required_ones()
    {
        XmlSchemaGuide empty = Guide("config.xsd", "<bag/>", out _);
        Assert.Equal(new[] { ("x", true), ("y", false), ("z", true) }, Names(empty.Elements(Path("bag"), 0)));

        XmlSchemaGuide filled = Guide("config.xsd", "<bag><x/><z/></bag>", out _);
        Assert.Equal(new[] { ("y", false) }, Names(filled.Elements(Path("bag"), 2)));
    }

    [Fact]
    public void The_help_of_an_element_suggestion_is_its_declaration_with_the_position_constraints()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config/>", out _);

        XmlElementSuggestion first = guide.Elements(Path("config"), 0)[0];

        Assert.Equal("first", first.Help.Title);
        Assert.Null(first.Help.Description);
        Assert.Equal(new[] { "xs:anyType" }, first.Help.Types);
        Assert.False(first.Help.Required);
        Assert.Equal(first.Name, first.Help.Title);
    }

    [Fact]
    public void Elements_of_a_path_that_does_not_exist_or_an_index_out_of_range_are_empty()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config/>", out _);

        Assert.Empty(guide.Elements(Path("missing"), 0));
        Assert.Empty(guide.Elements(Path("config"), 5));
        Assert.Empty(guide.Elements(Path("config"), -1));
    }

    // A schema without the element: nothing is said about it, and nothing throws.
    [Fact]
    public void A_document_element_the_schema_does_not_declare_gets_empty_answers()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<undeclared><child/></undeclared>", out _);

        Assert.Empty(guide.Elements(Path("undeclared"), 0));
        Assert.Empty(guide.Elements(Path("undeclared"), 1));
        Assert.Empty(guide.Attributes(Path("undeclared")).Suggestions);
        Assert.False(guide.Attributes(Path("undeclared")).OtherNames);
        Assert.Null(guide.Help(Path("undeclared"), PartKind.ElementName, 0).Title);
        Assert.Empty(guide.Elements(Path("undeclared", "child"), 0));
    }

    // ----- Prefixes and namespaces -----

    [Fact]
    public void In_a_default_namespace_names_have_no_prefix()
    {
        XmlSchemaGuide guide = Guide("ns.xsd", "<catalog xmlns=\"urn:cfg\"/>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("catalog"), 0);

        Assert.Equal(new[] { ("shape", true), ("circle", true), ("square", true) }, Names(elements));
        Assert.All(elements, item => Assert.Null(item.Prefix));
        Assert.All(elements, item => Assert.False(item.NeedsNamespace));
        Assert.All(elements, item => Assert.Equal("urn:cfg", item.NamespaceUri));
    }

    [Fact]
    public void A_namespace_with_a_prefix_in_scope_is_written_with_it_and_the_members_take_the_head_occurrence()
    {
        XmlSchemaGuide guide = Guide("ns.xsd", "<c:catalog xmlns:c=\"urn:cfg\"/>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("c:catalog"), 0);

        Assert.Equal(new[] { ("c:shape", true), ("c:circle", true), ("c:square", true) }, Names(elements));
        Assert.All(elements, item => Assert.Equal("c", item.Prefix));
        Assert.All(elements, item => Assert.Equal(new[] { "occurs 1–unbounded" }, item.Help.Constraints));
        Assert.Equal("circle", elements[1].LocalName);
    }

    [Fact]
    public void A_namespace_with_no_prefix_in_scope_is_marked_as_needing_one()
    {
        XmlSchemaGuide guide = Guide("ns.xsd", "<c:catalog xmlns:c=\"urn:cfg\"><c:circle/></c:catalog>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("c:catalog"), 1);

        Assert.Equal(new[] { ("c:shape", false), ("c:circle", false), ("c:square", false), ("note", false), (string.Empty, false) }, Names(elements));
        XmlElementSuggestion note = elements[3];
        Assert.Null(note.Prefix);
        Assert.True(note.NeedsNamespace);
        Assert.Equal("note", note.LocalName);
        Assert.Equal("urn:other", note.NamespaceUri);
        Assert.Equal(new[] { "occurs 0–1" }, note.Help.Constraints);
    }

    [Fact]
    public void A_namespace_declared_with_a_prefix_gives_that_prefix()
    {
        XmlSchemaGuide guide = Guide("ns.xsd", "<c:catalog xmlns:c=\"urn:cfg\" xmlns:o=\"urn:other\"><c:circle/></c:catalog>", out _);

        XmlElementSuggestion note = guide.Elements(Path("c:catalog"), 1)[3];

        Assert.Equal("o:note", note.Name);
        Assert.Equal("o", note.Prefix);
        Assert.False(note.NeedsNamespace);
    }

    // xs:any is a wildcard entry after the named elements of its sequence; the members of the substitution group are still expected.
    [Fact]
    public void A_wildcard_is_an_other_element_entry_and_an_invalid_sibling_is_left_out()
    {
        XmlSchemaGuide guide = Guide("ns.xsd", "<c:catalog xmlns:c=\"urn:cfg\"><c:bogus/><c:circle/><c:square/></c:catalog>", out _);

        IReadOnlyList<XmlElementSuggestion> elements = guide.Elements(Path("c:catalog"), 3);

        Assert.Equal(new[] { ("c:shape", false), ("c:circle", false), ("c:square", false), ("note", false), (string.Empty, false) }, Names(elements));
        XmlElementSuggestion any = elements[4];
        Assert.True(any.Wildcard);
        Assert.Equal(new[] { "occurs 0–1" }, any.Help.Constraints);
        Assert.Null(any.Declaration);
    }

    // ----- Attributes -----

    [Fact]
    public void Attributes_are_listed_required_first_and_the_present_ones_are_left_out()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server port=\"80\" host=\"x\"/>", out _);

        XmlAttributeSuggestions attributes = guide.Attributes(Path("server"));

        Assert.Equal(
            new[] { ("mode", true), ("kind", false), ("code", false), ("version", false) },
            attributes.Suggestions.Select(item => (item.Name, item.Required)).ToArray());
        Assert.False(attributes.OtherNames);
        Assert.All(attributes.Suggestions, item => Assert.Null(item.Prefix));
    }

    [Fact]
    public void Attributes_of_an_empty_element_are_all_offered_with_the_required_ones_first()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server/>", out _);

        XmlAttributeSuggestions attributes = guide.Attributes(Path("server"));

        Assert.Equal(
            new[] { ("port", true), ("mode", true), ("host", false), ("kind", false), ("code", false), ("version", false) },
            attributes.Suggestions.Select(item => (item.Name, item.Required)).ToArray());
    }

    [Fact]
    public void An_attribute_wildcard_allows_other_names_and_its_absence_does_not()
    {
        XmlSchemaGuide open = Guide("config.xsd", "<open/>", out _);
        XmlSchemaGuide closed = Guide("config.xsd", "<server/>", out _);

        Assert.True(open.Attributes(Path("open")).OtherNames);
        Assert.Equal(new[] { ("known", false) }, open.Attributes(Path("open")).Suggestions.Select(item => (item.Name, item.Required)).ToArray());
        Assert.False(closed.Attributes(Path("server")).OtherNames);
    }

    [Fact]
    public void Attributes_of_an_invalid_element_are_still_listed()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<worker/>", out _);

        Assert.Equal(
            new[] { ("label", true), ("note", true), ("scope", true), ("extra", false) },
            guide.Attributes(Path("worker")).Suggestions.Select(item => (item.Name, item.Required)).ToArray());
    }

    // ----- Help -----

    [Fact]
    public void The_help_of_the_root_element_is_its_documentation_and_it_is_not_required_at_the_document_level()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config/>", out _);

        SchemaHelp help = guide.Help(Path("config"), PartKind.ElementName, 0);

        Assert.Equal("config", help.Title);
        Assert.Equal("The root of the configuration.", help.Description);
        Assert.Empty(help.Types);
        Assert.False(help.Required);
        Assert.Empty(help.Constraints);
    }

    [Fact]
    public void The_help_of_a_required_element_is_required_at_its_position()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config><second/></config>", out _);

        SchemaHelp help = guide.Help(Path("config", "second"), PartKind.ElementName, 0);

        Assert.Equal("second", help.Title);
        Assert.True(help.Required);
        Assert.Null(help.Description);
    }

    [Fact]
    public void The_text_of_an_element_gives_the_element_declaration_with_its_named_type_and_facets()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<texts><count>42</count></texts>", out _);

        SchemaHelp help = guide.Help(Path("texts", "count"), PartKind.Text, 0);

        Assert.Equal("count", help.Title);
        Assert.Equal("How many.", help.Description);
        Assert.Equal(new[] { "countType" }, help.Types);
        Assert.Equal(new[] { "0–99" }, help.Constraints);
        Assert.True(help.Required);
    }

    [Fact]
    public void Of_several_documentations_the_english_one_wins_and_its_whitespace_is_collapsed()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<texts><count>1</count><memo/></texts>", out _);

        SchemaHelp help = guide.Help(Path("texts", "memo"), PartKind.ElementName, 0);

        Assert.Equal("English text here.", help.Description);
    }

    [Fact]
    public void An_attribute_name_and_value_give_the_attribute_declaration_with_port_facets_and_its_type()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server port=\"8080\"/>", out _);

        SchemaHelp byName = guide.Help(Path("server"), PartKind.AttributeName, 0);
        SchemaHelp byValue = guide.Help(Path("server"), PartKind.AttributeValue, 0);

        Assert.Equal(byName.Title, byValue.Title);
        Assert.Equal(byName.Constraints, byValue.Constraints);
        Assert.Equal("port", byName.Title);
        Assert.Equal("The port to listen on.", byName.Description);
        Assert.Equal(new[] { "portType" }, byName.Types);
        Assert.Equal(new[] { "1–65535" }, byName.Constraints);
        Assert.True(byName.Required);
        Assert.Empty(byName.Allowed);
    }

    [Fact]
    public void An_enumerated_attribute_lists_its_values_with_each_facet_documentation()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server mode=\"fast\"/>", out _);

        SchemaHelp help = guide.Help(Path("server"), PartKind.AttributeValue, 0);

        Assert.Equal("mode", help.Title);
        Assert.Equal("The mode.", help.Description);
        Assert.Equal(new[] { "xs:string" }, help.Types);
        Assert.Equal(
            new[] { new AllowedValue("fast", "Quick one."), new AllowedValue("slow", null) },
            help.Allowed);
        Assert.Empty(help.Constraints);
    }

    [Fact]
    public void A_built_in_type_is_named_with_the_xs_prefix_and_has_no_documentation()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server port=\"1\" host=\"h\" mode=\"fast\" kind=\"web\" code=\"abc\" version=\"3\"/>", out _);

        SchemaHelp version = guide.Help(Path("server"), PartKind.AttributeName, 5);

        Assert.Equal("version", version.Title);
        Assert.Equal(new[] { "xs:int" }, version.Types);
        Assert.Null(version.Description);
        Assert.Empty(version.Constraints);
        Assert.False(version.Required);
    }

    [Fact]
    public void A_string_type_with_length_and_pattern_gives_those_constraints()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server code=\"abc\"/>", out _);

        SchemaHelp help = guide.Help(Path("server"), PartKind.AttributeName, 0);

        Assert.Equal("code", help.Title);
        Assert.Equal(new[] { "xs:string" }, help.Types);
        Assert.Equal(new[] { "3–20 characters", "pattern [a-z]+" }, help.Constraints);
        Assert.False(help.Required);
    }

    [Fact]
    public void A_fixed_attribute_gives_its_value_and_the_fixed_constraint_and_a_default_gives_the_default()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server port=\"1\" host=\"x\" mode=\"fast\" kind=\"web\"/>", out _);

        SchemaHelp kind = guide.Help(Path("server"), PartKind.AttributeName, 3);
        SchemaHelp host = guide.Help(Path("server"), PartKind.AttributeName, 1);

        Assert.Equal("web", kind.Default);
        Assert.Equal(new[] { "fixed" }, kind.Constraints);
        Assert.Equal("localhost", host.Default);
        Assert.Empty(host.Constraints);
    }

    [Fact]
    public void A_part_that_is_not_a_name_or_value_and_an_undeclared_attribute_have_no_help()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server xmlns:x=\"urn:x\" x:foo=\"1\"/>", out _);

        Assert.Equal(SchemaHelp.Empty, guide.Help(Path("server"), PartKind.Comment, 0));
        Assert.Equal(SchemaHelp.Empty, guide.Help(Path("server"), PartKind.AttributeName, 1));
        Assert.Equal(SchemaHelp.Empty, guide.Help(Path("server"), PartKind.AttributeName, 7));
    }

    // ----- Skeletons -----

    [Fact]
    public void The_skeleton_of_a_text_only_element_is_its_default_text()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<texts/>", out _);
        XmlElementSuggestion label = guide.Elements(Path("texts"), 0).Single(item => item.Name == "label");

        XmlSkeleton? skeleton = guide.Skeleton(Path("texts"), label);

        Assert.NotNull(skeleton);
        Assert.Equal("label", skeleton.Name);
        Assert.Equal(string.Empty, skeleton.NamespaceUri);
        Assert.False(skeleton.NeedsNamespace);
        Assert.Empty(skeleton.Attributes);
        Assert.Equal("hello", skeleton.Text);
        Assert.Empty(skeleton.Children);
    }

    [Fact]
    public void The_skeleton_of_a_typed_text_element_without_a_default_has_empty_text()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<texts/>", out _);
        XmlElementSuggestion count = guide.Elements(Path("texts"), 0).Single(item => item.Name == "count");

        XmlSkeleton? skeleton = guide.Skeleton(Path("texts"), count);

        Assert.Equal("", skeleton?.Text);
    }

    [Fact]
    public void The_skeleton_of_an_element_has_its_required_attributes_with_the_first_enumeration_or_empty()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<server/>", out _);
        XmlElementSuggestion server = guide.Elements(NodePath.Empty, 0).Single(item => item.Name == "server");

        XmlSkeleton? skeleton = guide.Skeleton(NodePath.Empty, server);

        Assert.NotNull(skeleton);
        Assert.Equal(new[] { ("mode", "fast"), ("port", string.Empty) }, skeleton.Attributes);
        Assert.Null(skeleton.Text);
        Assert.Empty(skeleton.Children);
    }

    [Fact]
    public void The_skeleton_has_fixed_values_and_the_required_children_of_its_content_one_level_deep()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config/>", out _);
        XmlElementSuggestion worker = guide.Elements(NodePath.Empty, 0).Single(item => item.Name == "worker");

        XmlSkeleton? skeleton = guide.Skeleton(NodePath.Empty, worker);

        Assert.NotNull(skeleton);
        Assert.Equal(new[] { ("label", "fixed-label"), ("note", string.Empty), ("scope", "alpha") }, skeleton.Attributes);
        Assert.Null(skeleton.Text);
        XmlSkeleton step = Assert.Single(skeleton.Children);
        Assert.Equal("step", step.Name);
        Assert.Equal(new[] { ("id", string.Empty) }, step.Attributes);
        Assert.Null(step.Text);
        Assert.Empty(step.Children);
    }

    [Fact]
    public void The_skeleton_of_a_choice_takes_the_first_alternative_and_of_an_all_group_the_required_ones()
    {
        XmlSchemaGuide guide = Guide("config.xsd", "<config/>", out _);
        XmlElementSuggestion pick = guide.Elements(NodePath.Empty, 0).Single(item => item.Name == "pick");
        XmlElementSuggestion bag = guide.Elements(NodePath.Empty, 0).Single(item => item.Name == "bag");

        Assert.Equal(new[] { "alpha" }, guide.Skeleton(NodePath.Empty, pick)!.Children.Select(item => item.Name));
        Assert.Equal(new[] { "x", "z" }, guide.Skeleton(NodePath.Empty, bag)!.Children.Select(item => item.Name));
    }

    [Fact]
    public void A_wildcard_has_no_skeleton()
    {
        XmlSchemaGuide guide = Guide("ns.xsd", "<catalog xmlns=\"urn:cfg\"><circle/></catalog>", out _);
        XmlElementSuggestion wildcard = guide.Elements(Path("catalog"), 1).Single(item => item.Wildcard);

        Assert.Null(guide.Skeleton(Path("catalog"), wildcard));
    }

    [Fact]
    public void A_schema_that_is_not_an_xsd_gives_no_guide()
    {
        _files.Write("settings.json", "{ \"type\": \"object\" }");
        DocumentSchema schema = DocumentSchema.Load(
            new SchemaChoice(_files.Uri("settings.json"), SchemaOrigin.UserPick, null, null),
            XsdFolder.Resolver(),
            XsdTestSupport.Xml);
        ConfigDocument document = ModelTestSupport.Parse("<config/>", XsdTestSupport.Xml);

        Assert.Equal(DocumentSchemaState.Failed, schema.State);
        Assert.Null(schema.XmlGuide(document));
    }
}
