namespace Shared.Processes;

/// <summary>The outcome of one input choices run: the values the program listed, or the reason it failed.</summary>
public sealed record InputChoicesResult
{
    private InputChoicesResult()
    {
    }

    /// <summary>True when the program exited with code 0 and its output was a valid array of values.</summary>
    public bool Succeeded => Choices is not null;

    /// <summary>The values the program listed, in output order, without repeats. Null when the run failed.</summary>
    public IReadOnlyList<string>? Choices { get; private init; }

    /// <summary>
    /// One line saying why the run failed, or null when it succeeded. It never contains a value from the program's output; the
    /// positions of a bad element may appear in it.
    /// </summary>
    public string? Error { get; private init; }

    /// <summary>The last characters of the program's standard error, trimmed; empty when there is none.</summary>
    public string StdErr { get; private init; } = "";

    /// <summary>The program's exit code, or null when it did not exit on its own (it could not start, timed out, or was stopped for its output size).</summary>
    public int? ExitCode { get; private init; }

    /// <summary>Time from the start of the run to its end.</summary>
    public TimeSpan Elapsed { get; private init; }

    /// <summary>A successful run that listed <paramref name="choices"/>.</summary>
    internal static InputChoicesResult Success(IReadOnlyList<string> choices, string stdErr, int? exitCode, TimeSpan elapsed) =>
        new()
        {
            Choices = choices,
            StdErr = stdErr,
            ExitCode = exitCode,
            Elapsed = elapsed,
        };

    /// <summary>A failed run with the one-line <paramref name="error"/>.</summary>
    public static InputChoicesResult Failure(string error, string stdErr, int? exitCode, TimeSpan elapsed) =>
        new()
        {
            Error = error,
            StdErr = stdErr,
            ExitCode = exitCode,
            Elapsed = elapsed,
        };
}
