using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The XML skeleton edit (S5), pure: a name the guide marks as needing its namespace declares it on its own element, the empty namespace under a
/// default namespace is undeclared, the children follow in order with their ordinals, and the inserted node's path is the one the edit names.
/// </summary>
public sealed class XmlSkeletonInsertTests
{
    private static readonly IConfigFormat Xml = Formats.ForPath("site.xml")!;

    [Fact]
    public void A_name_that_needs_its_namespace_declares_it_as_its_first_attribute()
    {
        ConfigDocument document = Document("<root/>");
        var skeleton = new XmlSkeleton("item", "urn:x", NeedsNamespace: true, [("name", "")], null, []);

        SkeletonEdit built = XmlSkeletonInsert.Build(document, RootElement(document), 0, skeleton);

        Assert.Equal("<root>\n  <item xmlns=\"urn:x\" name=\"\" />\n</root>", Applied(document, built.Edit));
        Assert.Equal("item", ((ElementStep)built.Node.Steps[^1]).Name);
    }

    [Fact]
    public void A_name_in_the_empty_namespace_under_a_default_namespace_undeclares_it()
    {
        ConfigDocument document = Document("<root xmlns=\"urn:d\"/>");
        var skeleton = new XmlSkeleton("item", string.Empty, NeedsNamespace: true, [], null, []);

        SkeletonEdit built = XmlSkeletonInsert.Build(document, RootElement(document), 0, skeleton);

        Assert.Equal("<root xmlns=\"urn:d\">\n  <item xmlns=\"\" />\n</root>", Applied(document, built.Edit));
    }

    [Fact]
    public void Required_children_follow_in_order_each_with_the_ordinal_of_its_name_among_its_siblings()
    {
        ConfigDocument document = Document("<root/>");
        var first = new XmlSkeleton("c", string.Empty, NeedsNamespace: false, [("id", "")], null, []);
        var second = new XmlSkeleton("c", string.Empty, NeedsNamespace: false, [], null, []);
        var skeleton = new XmlSkeleton("item", string.Empty, NeedsNamespace: false, [], null, [first, second]);

        SkeletonEdit built = XmlSkeletonInsert.Build(document, RootElement(document), 0, skeleton);
        ConfigDocument applied = document.Apply(built.Edit).Document;

        Assert.Equal("<root>\n  <item>\n    <c id=\"\" />\n    <c />\n  </item>\n</root>", Applied(document, built.Edit));
        // The second c is the second element of its name under item: its ordinal is 1, and the first's is 0.
        DocNode item = applied.Resolve(built.Node)!;
        var children = item.Children.Where(child => child.Kind == NodeKind.XmlElement).ToList();
        Assert.Equal([0, 1], children.Select(child => ((ElementStep)child.Path.Steps[^1]).Ordinal));
    }

    private static ConfigDocument Document(string text) => ConfigDocument.Load(Encoding.UTF8.GetBytes(text), null, Xml);

    private static NodePath RootElement(ConfigDocument document) => document.Root.Children.Single(child => child.Kind == NodeKind.XmlElement).Path;

    private static string Applied(ConfigDocument document, EditOp op) => document.Apply(op).Document.Source.Text;
}
