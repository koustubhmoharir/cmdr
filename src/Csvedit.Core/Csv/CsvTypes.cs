namespace Csvedit.Core.Csv;

/// <summary>Byte encoding of a CSV file.</summary>
public enum CsvEncoding { Utf8, Utf8Bom, Utf16LE, Utf16BE }

/// <summary>Encoding and field delimiter of a file.</summary>
public sealed record CsvFormat(CsvEncoding Encoding, char Delimiter)
{
    /// <summary>The limits that keep reading bounded. Default is the CsvLimits values.</summary>
    public CsvReadLimits Limits { get; init; } = CsvReadLimits.Default;

    /// <summary>True when rows written from values (inserted rows, and the changed fields of edited rows) quote every field.</summary>
    public bool QuoteAll { get; init; }
}

/// <summary>Detected encoding; Error is null when the content is valid.</summary>
public sealed record CsvEncodingCheck(CsvEncoding Encoding, string? Error);

/// <summary>Limits that keep reading bounded. Default is the CsvLimits values.</summary>
public sealed record CsvReadLimits
{
    /// <summary>Creates limits; each must be at least 1.</summary>
    public CsvReadLimits(int maxFieldChars, int maxFields, int maxQuotedUnits)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFieldChars, 1, nameof(maxFieldChars));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFields, 1, nameof(maxFields));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxQuotedUnits, 1, nameof(maxQuotedUnits));
        MaxFieldChars = maxFieldChars;
        MaxFields = maxFields;
        MaxQuotedUnits = maxQuotedUnits;
    }

    /// <summary>The longest value returned, in UTF-16 chars; longer values are cut and listed in CsvRecord.Truncated.</summary>
    public int MaxFieldChars { get; }

    /// <summary>The number of fields returned per record; the rest are counted in CsvRecord.HiddenFields.</summary>
    public int MaxFields { get; }

    /// <summary>The longest quoted field, in code units from its opening quote; a longer one makes the record malformed.</summary>
    public int MaxQuotedUnits { get; }

    /// <summary>The CsvLimits values.</summary>
    public static CsvReadLimits Default { get; } = new(CsvLimits.MaxFieldChars, CsvLimits.MaxFields, CsvLimits.MaxQuotedUnits);

    public void Deconstruct(out int maxFieldChars, out int maxFields, out int maxQuotedUnits)
    {
        maxFieldChars = MaxFieldChars;
        maxFields = MaxFields;
        maxQuotedUnits = MaxQuotedUnits;
    }
}

/// <summary>
/// The default limits of reading: CsvReadLimits.Default uses these values. A format may set its own limits.
/// </summary>
public static class CsvLimits
{
    /// <summary>The longest value returned, in UTF-16 chars (Excel's cell limit). Longer values are cut and listed in CsvRecord.Truncated.</summary>
    public const int MaxFieldChars = 32_767;

    /// <summary>The number of fields returned per record; the rest are counted in CsvRecord.HiddenFields.</summary>
    public const int MaxFields = 100;

    /// <summary>The longest quoted field, in code units from its opening quote. A longer one makes the record malformed.</summary>
    public const int MaxQuotedUnits = 1_048_576;
}

/// <summary>The raw bytes [Start, End) of a field, quotes included, delimiter and terminator excluded.</summary>
public readonly record struct CsvFieldSpan(long Start, long End);

/// <summary>A physical line. End is after the terminator; Text excludes it and is cut at the format's limits (CsvLimits.MaxFieldChars by default) when Truncated.</summary>
public sealed record CsvLine(long Start, long End, string Text)
{
    /// <summary>True when Text was cut at the format's limits (CsvLimits.MaxFieldChars by default) chars.</summary>
    public bool Truncated { get; init; }
}

/// <summary>
/// A record. [Start, End) is the raw byte span including the terminator
/// (TerminatorLength bytes, 0 if the record ends at EOF). A non-null Error marks a malformed record.
/// </summary>
public sealed record CsvRecord(long Start, long End, int TerminatorLength, string[] Fields, string? Error)
{
    /// <summary>The raw bytes of each of Fields: one span per entry.</summary>
    public CsvFieldSpan[] Spans { get; init; } = [];

    /// <summary>Ascending indices of Fields whose value was cut at the format's limits (CsvLimits.MaxFieldChars by default) chars. Empty when none.</summary>
    public int[] Truncated { get; init; } = [];

    /// <summary>
    /// The number of fields after the first returned by the format's limits (CsvLimits.MaxFields by default) that were not returned. Their raw bytes are
    /// [Spans[^1].End, End - TerminatorLength), starting with the delimiter that follows the last span.
    /// </summary>
    public int HiddenFields { get; init; }
}

/// <summary>A page of records. End is the start of the next page; AtEnd is true when End is the stream length.</summary>
public sealed record CsvPage(long Start, long End, IReadOnlyList<CsvRecord> Records, bool AtEnd);

/// <summary>One row of a replacement range.</summary>
public abstract record CsvRowEdit;

/// <summary>Keeps originals[Index] byte for byte.</summary>
public sealed record KeepRow(int Index) : CsvRowEdit;

/// <summary>An edited or inserted row.</summary>
public sealed record NewValues(string[] Fields) : CsvRowEdit;

/// <summary>NewEnd is the end of the written rows; Delta is NewEnd minus the old end.</summary>
public sealed record CsvSaveResult(long NewEnd, long Delta);

/// <summary>A record that matched a scan, with its 1-based row number.</summary>
public sealed record CsvMatch(CsvRecord Record, long RowNumber);

/// <summary>
/// Matches of a scan. ResumeOffset and ResumeRowNumber continue the scan after the last match;
/// AtEnd is true when ResumeOffset is the stream length.
/// </summary>
public sealed record CsvScanResult(IReadOnlyList<CsvMatch> Matches, long ResumeOffset, long ResumeRowNumber, bool AtEnd);

/// <summary>One row written by a range edit.</summary>
public abstract record CsvOutputRow;

/// <summary>The record's bytes copied from the file as they are.</summary>
public sealed record RawRow(CsvRecord Record) : CsvOutputRow;

/// <summary>A row encoded with the format's delimiter and the newline.</summary>
public sealed record FieldsRow(string[] Fields) : CsvOutputRow;

/// <summary>Text written as is, encoded, with no quoting and no terminator added (replaced skipped lines).</summary>
public sealed record TextRow(string Text) : CsvOutputRow;

/// <summary>
/// A record written from Fields with the original's layout. A null field is the original's raw bytes, a value is
/// encoded as FormatRecord encodes a field, and the original's hidden fields are copied raw after the last field.
/// </summary>
public sealed record EditedRow(CsvRecord Original, string?[] Fields) : CsvOutputRow;

/// <summary>Replaces the bytes [Start, End) of the file with Rows. Zero-length edits are insertions.</summary>
public sealed record CsvRangeEdit(long Start, long End, IReadOnlyList<CsvOutputRow> Rows);

/// <summary>Per edit, the new length minus the old length.</summary>
public sealed record CsvRangesResult(IReadOnlyList<long> Deltas);

/// <summary>
/// RowsChanged counts the records written with changed fields; MalformedSkipped the matching malformed records left raw;
/// TruncatedSkipped the matching truncated values, which are never changed; CellsChanged the fields whose value changed.
/// </summary>
public sealed record CsvReplaceAllResult(long RowsChanged, long MalformedSkipped)
{
    /// <summary>The number of matching truncated values left unchanged.</summary>
    public long TruncatedSkipped { get; init; }

    /// <summary>The number of fields whose value changed, over all the changed records.</summary>
    public long CellsChanged { get; init; }
}
