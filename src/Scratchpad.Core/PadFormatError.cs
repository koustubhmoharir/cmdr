namespace Scratchpad.Core;

/// <summary>Why a text is not a scratchpad.</summary>
/// <param name="Line">The line, from 1.</param>
/// <param name="Message">A short sentence without the line number.</param>
public sealed record PadFormatError(int Line, string Message);
