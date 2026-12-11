using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Creates real CSV documents and parses formulas for the engine tests.</summary>
internal static class FormulaTestDocument
{
    /// <summary>Reads test CSV files without a header.</summary>
    internal static CsvLayout Layout { get; } = new(',', 0, false, CsvEncoding.Utf8, "\n", QuoteAll: false);

    /// <summary>Opens a new test file and optionally drains posted index batches to completion.</summary>
    internal static CsvDocument Open(string path, PostQueue queue, string csv, DocumentOptions? options = null, bool waitForIndex = true)
    {
        File.WriteAllText(path, csv);
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post, options);
        if (waitForIndex) queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    /// <summary>Binds formula texts to columns appended to the file columns and installs their definitions.</summary>
    internal static ColumnMap Install(CsvDocument document, int fileColumns, int entryRow, params string[] texts)
    {
        var map = new ColumnMap(fileColumns, Enumerable.Range(0, texts.Length).Select(id => (id, fileColumns - 1)).ToArray());
        FormulaSet set = FormulaSet.Empty;
        for (int id = 0; id < texts.Length; id++)
        {
            FormulaParseResult parsed = FormulaParser.Parse(texts[id], map.View, ColumnId.Formula(id), entryRow);
            Assert.Null(parsed.Message);
            set = set.Insert(fileColumns - 1, id, texts[id], Assert.IsType<Formula>(parsed.Formula));
        }

        document.EditFormulas(set);
        return map;
    }
}
