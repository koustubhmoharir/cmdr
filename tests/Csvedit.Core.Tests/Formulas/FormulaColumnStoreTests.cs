using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;
using TempFolder = Csvedit.Core.Tests.Document.TempFolder;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Checks both forms of a column store and the lifetime of its spill file.</summary>
public sealed class FormulaColumnStoreTests
{
    /// <summary>Round-trips every value kind, including long text and unpaired UTF-16 code units.</summary>
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(500, 80000, true)]
    [InlineData(200000, 0, false)]
    public void RoundTripsValuesAcrossPages(int budget, int cacheBudget, bool spills)
    {
        using var directory = new TempFolder();
        string path = directory.File("values");
        long diskBytes = 0;
        FormulaValue[] kinds =
        [
            FormulaValue.Blank, FormulaValue.FromNumber(-123.75), FormulaValue.FromNumber(-0d),
            FormulaValue.FromText(""), FormulaValue.FromText("😀\ud800\udfff\ud800!"),
            FormulaValue.ValueError, FormulaValue.DivideByZero, FormulaValue.ReferenceError,
            FormulaValue.NumberError, FormulaValue.Unavailable, FormulaValue.NotAvailable,
            FormulaValue.FromDecimal(0.0000000000000000000000000001m), FormulaValue.FromInteger(long.MinValue),
            FormulaValue.FromBoolean(true), FormulaValue.FromDate(new DateTime(2024, 2, 29)),
            FormulaValue.FromDateTime(new DateTime(2026, 1, 1, 1, 23, 45)),
            FormulaValue.FromDateTime(new DateTime(2026, 1, 1, 1, 23, 45), TimeSpan.FromMinutes(330)),
        ];
        FormulaValue[] expected = Enumerable.Range(0, 520).Select(i => kinds[i % kinds.Length]).ToArray();
        expected[258] = FormulaValue.FromText(new string('x', FormulaValue.MaxTextLength - 1) + '\ud800');
        using (var store = new FormulaColumnStore(budget,
            () => new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete, 4096, FileOptions.DeleteOnClose),
            bytes => diskBytes += bytes, new FormulaColumnStore.PageCache(cacheBudget)))
        {
            foreach (FormulaValue value in expected) store.Append(value);
            Assert.Equal(expected[258], store.Read(258));
            store.Seal();
            Assert.Equal(spills, File.Exists(path));
            Assert.Equal(expected, Enumerable.Range(0, expected.Length).Reverse().Select(store.Read).Reverse());
            Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(store.Read(2).Number));
            Assert.Equal(FormulaValue.Blank, store.Read(expected.Length));
            Assert.True(store.MemoryBytes <= budget);
            Assert.Equal(spills, diskBytes > 0);
            Assert.Throws<InvalidOperationException>(() => store.Append(FormulaValue.Blank));
        }
        Assert.False(File.Exists(path));
        Assert.Equal(0, diskBytes);
    }
}
