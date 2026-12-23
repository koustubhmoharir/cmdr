using Dbx.Core.Catalog;
using Dbx.Core.Providers;
using Xunit;

namespace Dbx.Core.Tests.Catalog;

public sealed class DraftPasteTests
{
    [Fact]
    public void BlockIsAtomicAndSupportsKeyDisplay()
    {
        var draft = new TableDraft("", "t", [new DraftColumn()]);
        var result = DraftPaste.Apply(draft, 0, 0, [["id", "numeric(18,2)", "NOT NULL", "PK 1", "0"]]);
        Assert.Equal(1, result.Columns[0].Key);
        Assert.Equal("numeric(18,2)", result.Columns[0].Type);
        Assert.Equal("", draft.Columns[0].Name);
        Assert.Throws<FormatException>(() => DraftPaste.Apply(draft, 0, 2, [["maybe"]]));
    }

    [Fact]
    public void SamplePreservesLeadingZeroes()
    {
        var columns = DraftSample.Infer("id,name\n001,A\n002,B", true, KnownProviders.PostgreSql);
        Assert.Equal("text", columns[0].Column.Type);
        Assert.True(columns[0].Column.Nullable);
    }
    [Fact]
    public void InfersExactDecimalBooleanAndIsoDateFromQuotedCsv()
    {
        var columns = DraftSample.Infer("amount,enabled,day,label\n12.30,true,2025-01-31,\"a,b\"\n1.2,false,2024-02-29,x", true, KnownProviders.PostgreSql);
        Assert.Equal("numeric(4,2)", columns[0].Column.Type);
        Assert.Equal("boolean", columns[1].Column.Type);
        Assert.Equal("date", columns[2].Column.Type);
        Assert.Equal("text", columns[3].Column.Type);
        Assert.Contains("decimal", columns[0].Evidence);
    }

    [Fact]
    public void RejectsEmptySampleAndPreservesAmbiguousDatesAndLeadingZeros()
    {
        Assert.Throws<FormatException>(() => DraftSample.Infer("", false, KnownProviders.PostgreSql));
        var columns = DraftSample.Infer("01.20,01/02/2025\n02.30,02/03/2025", false, KnownProviders.PostgreSql);
        Assert.All(columns, c => Assert.Equal("text", c.Column.Type));
    }
}
