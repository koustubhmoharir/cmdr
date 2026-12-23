using System.Diagnostics.CodeAnalysis;

namespace Scratchpad.Core;

/// <summary>What reading a text gives: the scratchpad, or why the text is none. Exactly one of the two is set.</summary>
public sealed record PadReadResult
{
    internal PadReadResult(Pad pad) => Pad = pad;

    internal PadReadResult(PadFormatError error) => Error = error;

    /// <summary>The scratchpad, or null.</summary>
    public Pad? Pad { get; }

    /// <summary>Why the text is not a scratchpad, or null.</summary>
    public PadFormatError? Error { get; }

    /// <summary>Whether <see cref="Pad"/> is set.</summary>
    [MemberNotNullWhen(true, nameof(Pad))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool Success => Pad is not null;
}
