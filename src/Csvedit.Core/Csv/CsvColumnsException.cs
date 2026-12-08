namespace Csvedit.Core.Csv;

/// <summary>Why a record cannot be changed by a column operation.</summary>
public enum CsvColumnsProblem
{
    /// <summary>The record has more fields than the format's limit: its hidden fields cannot be moved.</summary>
    HiddenFields,

    /// <summary>A malformed record that must change has a value longer than the format's limit: it cannot be written faithfully.</summary>
    TruncatedMalformed,
}

/// <summary>
/// A column operation refused a record. Record is 0-based and counted from the start of the transform, so a header at the start is record 0.
/// The message is generic; the caller that knows the layout states the row for the user.
/// </summary>
public sealed class CsvColumnsException : Exception
{
    /// <summary>Creates the exception for the record and the reason.</summary>
    public CsvColumnsException(long record, CsvColumnsProblem problem)
        : base("A record cannot be changed by a column operation.")
    {
        Record = record;
        Problem = problem;
    }

    /// <summary>The 0-based index of the refused record, counted from the start of the transform.</summary>
    public long Record { get; }

    /// <summary>Why the record is refused.</summary>
    public CsvColumnsProblem Problem { get; }
}
