using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

public sealed class FormulaReferencesTests
{
    [Fact]
    public void CyclesAtCaretRepeatedly()
    {
        var state = (Text: "=A123", Anchor: 5, Caret: 5);
        foreach (string expected in new[] { "=$A$123", "=A$123", "=$A123", "=A123" })
        {
            state = FormulaReferences.Cycle(state.Text, state.Anchor, state.Caret);
            Assert.Equal(expected, state.Text);
            Assert.Equal(expected.Length, state.Caret);
            Assert.Equal(state.Caret, state.Anchor);
        }
    }

    [Theory]
    [InlineData(1, 6)]
    [InlineData(6, 1)]
    public void CyclesBothSelectedEndpointsAndPreservesDirection(int anchor, int caret)
    {
        var result = FormulaReferences.Cycle("=A1:B2", anchor, caret);
        Assert.Equal("=$A$1:$B$2", result.Text);
        Assert.Equal(anchor == 1 ? 1 : 10, result.Anchor);
        Assert.Equal(caret == 1 ? 1 : 10, result.Caret);
        var next = FormulaReferences.Cycle(result.Text, result.Anchor, result.Caret);
        Assert.Equal("=A$1:B$2", next.Text);
    }

    [Fact]
    public void TogglesWholeColumnEndpoints()
    {
        var result = FormulaReferences.Cycle("=SUM(A:B)", 5, 8);
        Assert.Equal("=SUM($A:$B)", result.Text);
        Assert.Equal("=SUM(A:B)", FormulaReferences.Cycle(result.Text, result.Anchor, result.Caret).Text);
    }

    [Fact]
    public void FindsCellWithUtf16OffsetsAndFlags()
    {
        var found = FormulaReferences.At("😀+$b$012", 5);
        Assert.Equal((3, 6, 1, 12, true, true), found);
        Assert.NotNull(FormulaReferences.At("=A1", 1));
        Assert.NotNull(FormulaReferences.At("=A1", 3));
    }

    [Fact]
    public void CyclesReferencesAroundComparisonsAndPercent()
    {
        var result = FormulaReferences.Cycle("=A1%<=B2", 1, 8);
        Assert.Equal("=$A$1%<=$B$2", result.Text);
    }

    [Theory]
    [InlineData("=TRUE", 3)]
    [InlineData("=FALSE", 3)]
    [InlineData("=\"A1\"", 3)]
    [InlineData("=\"A1", 3)]
    [InlineData("=LOG10(", 3)]
    [InlineData("=1E10", 3)]
    [InlineData("=#REF!", 3)]
    [InlineData("=A0", 2)]
    [InlineData("=A$", 2)]
    [InlineData("=A1B2", 2)]
    public void IgnoresNonReferences(string text, int caret)
    {
        Assert.Null(FormulaReferences.At(text, caret));
        Assert.Equal((text, caret, caret), FormulaReferences.Cycle(text, caret, caret));
    }
}
