namespace Scratchpad.Core;

/// <summary>Ends the reading of a text that is not a scratchpad. It does not leave the library.</summary>
internal sealed class PadSyntaxException : Exception
{
    /// <summary>An error at a line, counted from 0.</summary>
    public PadSyntaxException(int line, string message)
        : base(message) => Line = line;

    public int Line { get; }
}
