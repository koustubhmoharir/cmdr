namespace Cmdr.Core.Session;

/// <summary>
/// The outcome of listing the values of one input (see <see cref="Session.RunInputChoicesAsync"/>): the values the program listed, or a
/// message, for one line of a dialog, saying why the listing failed.
/// </summary>
public sealed class InputChoicesOutcome
{
    private InputChoicesOutcome(IReadOnlyList<string>? choices, bool suggest, string? failure)
    {
        Choices = choices;
        Suggest = suggest;
        Failure = failure;
    }

    /// <summary>The values the program listed, in output order, without repeats. Null when the listing failed.</summary>
    public IReadOnlyList<string>? Choices { get; }

    /// <summary>
    /// True when the listing succeeded for a declaration in suggest mode (see <see cref="Cmdr.Core.Config.InputChoicesMode.Suggest"/>): the listed values
    /// are only suggestions, and the input accepts any value. False for search mode and for a failed listing.
    /// </summary>
    public bool Suggest { get; }

    /// <summary>
    /// One line saying why the listing failed (for example <c>listing failed: exited with code 3 (boom)</c>), or null when it succeeded.
    /// </summary>
    public string? Failure { get; }

    /// <summary>True when the program listed values.</summary>
    public bool Succeeded => Choices is not null;

    internal static InputChoicesOutcome Listed(IReadOnlyList<string> choices, bool suggest) => new(choices, suggest, null);

    internal static InputChoicesOutcome Failed(string failure) => new(null, false, failure);
}
