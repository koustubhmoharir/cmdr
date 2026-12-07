using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// The rows of a generation's base, as the edit overlay reads them. <see cref="RowCount"/> grows while the background index
/// scans. The app adapts the record index and the page cache to this interface; tests use an in-memory fake.
/// UI thread only, like the overlay that reads it.
/// </summary>
public interface IBaseRows
{
    /// <summary>The number of base rows indexed so far. Never decreases.</summary>
    int RowCount { get; }

    /// <summary>The record of base row <paramref name="row"/> (0 ≤ row &lt; RowCount), as the reader returns it.</summary>
    CsvRecord Record(int row);

    /// <summary>The header record, or null when the file has no header row.</summary>
    CsvRecord? Header { get; }

    /// <summary>The largest number of fields of a base row indexed so far, hidden fields included.</summary>
    int MaxFieldCount { get; }
}
