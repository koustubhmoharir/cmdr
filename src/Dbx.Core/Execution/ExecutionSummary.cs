namespace Dbx.Core.Execution;

/// <summary>How a run ended.</summary>
/// <param name="Elapsed">The time from the start of the run to its end.</param>
/// <param name="Cancelled">True when the run was cancelled. A cancelled run has no <paramref name="Error"/>.</param>
/// <param name="Error">The message of the error that ended the run, or null when it did not fail.</param>
/// <param name="ErrorLine">The editor line of the error (one-based), or null when the error has no position.</param>
public sealed record ExecutionSummary(TimeSpan Elapsed, bool Cancelled, string? Error, int? ErrorLine);
