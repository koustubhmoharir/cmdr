namespace Shared.Tui.Files;

/// <summary>Whether a run of a date format is a date, a time, or only literal text (which a format with no date or time has).</summary>
public enum ModifiedRunKind
{
    /// <summary>Literal text, with no date or time in it.</summary>
    Literal,

    /// <summary>A part of the format that shows the date.</summary>
    Date,

    /// <summary>A part of the format that shows the time.</summary>
    Time,
}

/// <summary>A run of a date format: a stretch of the pattern that is a date or a time, with the literal text that follows it.</summary>
/// <param name="Format">The pattern of the run, as it is in the whole pattern.</param>
/// <param name="Kind">Whether the run shows the date or the time.</param>
public readonly record struct ModifiedRun(string Format, ModifiedRunKind Kind);
