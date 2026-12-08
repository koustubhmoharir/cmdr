using System.Diagnostics.CodeAnalysis;

namespace Cmdr.Core.Config;

/// <summary>
/// The entries of a <c>secret</c> list. An entry is an environment variable name, or <c>input:NAME</c>, which marks the input placeholder
/// NAME as secret: the input dialog masks its value. An input entry is not an environment variable name, so it is left out wherever the
/// names of secret variables are taken. Input entries need format 3.
/// </summary>
public static class SecretEntries
{
    /// <summary>The prefix of an input entry.</summary>
    public const string InputPrefix = "input:";

    /// <summary>True for an entry of the form <c>input:NAME</c>, whatever NAME is (see <see cref="Shared.Processes.Placeholders.IsInputName"/>).</summary>
    public static bool IsInput([NotNullWhen(true)] string? entry) =>
        entry is not null && entry.StartsWith(InputPrefix, StringComparison.Ordinal);

    /// <summary>The NAME of an input entry (see <see cref="IsInput"/>).</summary>
    public static string InputName(string entry) => entry[InputPrefix.Length..];

    /// <summary>True when any entry of the list is an input entry. Null means none.</summary>
    public static bool HasInput(IEnumerable<string?>? entries) => entries?.Any(IsInput) ?? false;

    /// <summary>The entries that are environment variable names: the input entries are left out.</summary>
    public static IEnumerable<string> EnvNames(IEnumerable<string>? entries) =>
        (entries ?? Array.Empty<string>()).Where(entry => !IsInput(entry));
}
