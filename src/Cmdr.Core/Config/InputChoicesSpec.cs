using System.Text.Json.Serialization;

namespace Cmdr.Core.Config;

/// <summary>
/// A program that lists the values allowed for an input placeholder (<c>${input:NAME}</c>): the <c>inputChoices</c> setting of a file,
/// group or command, keyed by the input name (see <see cref="CmdrConfig.InputChoices"/>). The settings are read and validated here; the
/// program is not run. It prints a JSON array of strings.
/// </summary>
public class InputChoicesSpec
{
    /// <summary>Executable to run. Required.</summary>
    public string Program { get; set; } = "";

    /// <summary>Arguments, passed as an argument list (no quoting). May not use inputs.</summary>
    public List<string> Args { get; set; } = new();

    /// <summary>Working directory; relative paths resolve against the directory of the level that declares the list. Null means that directory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cwd { get; set; }

    /// <summary>Seconds the program may run before it is stopped. Null means <see cref="EnvScriptSpec.DefaultTimeoutSeconds"/>; must be greater than 0 when set.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TimeoutSeconds { get; set; }

    /// <summary>Returns a deep copy: the arguments are copied.</summary>
    public InputChoicesSpec Clone() => new()
    {
        Program = Program,
        Args = Args is null ? new List<string>() : new List<string>(Args),
        Cwd = Cwd,
        TimeoutSeconds = TimeoutSeconds,
    };

    /// <summary>A deep copy of an <c>inputChoices</c> dictionary, or null for none.</summary>
    internal static Dictionary<string, InputChoicesSpec>? CopyOf(IReadOnlyDictionary<string, InputChoicesSpec>? choices) =>
        choices is null ? null : choices.ToDictionary(entry => entry.Key, entry => entry.Value.Clone(), StringComparer.Ordinal);
}
