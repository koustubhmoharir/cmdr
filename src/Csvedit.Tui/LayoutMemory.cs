using Csvedit.Core.Document;

namespace Csvedit.Tui;

/// <summary>
/// The layouts remembered per file, for the windows and the open flow: a store's entry is found by the file's full path, and a layout with
/// its frozen columns is remembered. Without a store (no profile folder) nothing is remembered, and every file is guessed again.
/// </summary>
internal sealed class LayoutMemory(LayoutStore? store)
{
    /// <summary>The remembered layout of a file, or null when none is remembered (or there is no store).</summary>
    /// <param name="path">The file's full path.</param>
    public StoredLayout? Find(string path) => store?.Find(path);

    /// <summary>
    /// Remembers the layout of a file with its frozen columns. The column widths set by hand are kept while the three choices stay the same;
    /// a changed layout starts with none, since its columns are other columns.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="layout">The layout the file is opened with.</param>
    /// <param name="frozenColumns">The frozen columns.</param>
    /// <returns>The message of a failed save, or null.</returns>
    public string? Remember(string path, CsvLayout layout, int frozenColumns)
    {
        if (store is null)
        {
            return null;
        }

        StoredLayout? previous = store.Find(path);
        IReadOnlyDictionary<int, int> widths = previous is { } kept
            && kept.Delimiter == layout.Delimiter
            && kept.SkipLines == layout.SkipLines
            && kept.HasHeader == layout.HasHeader
                ? kept.ColumnWidths
                : new Dictionary<int, int>();
        store.Remember(path, new StoredLayout(layout.Delimiter, layout.SkipLines, layout.HasHeader, frozenColumns, widths));
        return store.LastError;
    }
}
