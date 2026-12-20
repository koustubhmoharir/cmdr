using Dbx.Core.Catalog;
using Dbx.Tui;

namespace Dbx.Tests;

public sealed class DraftFillTests
{
    private static CatalogDetails Table(string schema, string type) => new(
        new CatalogObjectRef(schema, "source"), [],
        [new CatalogColumn(1, "price", type, false, null, null, null, [])], [], [], null);

    [Fact]
    public void Same_schema_takes_precedence_and_conflicts_are_not_guessed()
    {
        var draft = new TableDraft("sales", "target", [new("price")]);
        var proposal = Assert.Single(TableDesignerView.ProposeTypes(draft, [Table("sales", "decimal"), Table("other", "text")]));
        Assert.Equal("decimal", proposal.Type);
        Assert.Empty(TableDesignerView.ProposeTypes(draft, [Table("sales", "decimal"), Table("sales", "text"), Table("other", "decimal")]));
    }

    [Fact]
    public void Suffix_requires_two_unanimous_typed_peers_and_preserves_explicit_types()
    {
        var draft = new TableDraft("sales", "target", [new("total_amount"), new("net_amount", "decimal"), new("tax_amount", "decimal"), new("price", "text")]);
        var proposal = Assert.Single(TableDesignerView.ProposeTypes(draft, [Table("sales", "int")]));
        Assert.Equal(0, proposal.Row);
        Assert.Equal("decimal", proposal.Type);
        Assert.Equal("text", draft.Columns[3].Type);
        var conflicting = draft with { Columns = [new("total_amount"), new("net_amount", "decimal"), new("tax_amount", "int")] };
        Assert.Empty(TableDesignerView.ProposeTypes(conflicting, []));
    }
}
