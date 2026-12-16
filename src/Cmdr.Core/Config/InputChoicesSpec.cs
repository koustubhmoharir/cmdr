using System.Text.Json.Serialization;
using Shared.Processes;

namespace Cmdr.Core.Config;

/// <summary>How the values an <c>inputChoices</c> program lists are used for its input.</summary>
[JsonConverter(typeof(InputChoicesModeJsonConverter))]
public enum InputChoicesMode
{
    /// <summary>The input accepts only the listed values. This is the default. Serialized as "search".</summary>
    [JsonStringEnumMemberName("search")]
    Search,

    /// <summary>The listed values are only suggestions: the input accepts any value. Serialized as "suggest".</summary>
    [JsonStringEnumMemberName("suggest")]
    Suggest,
}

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

    /// <summary>
    /// Whether the listed values are the only ones accepted (<see cref="InputChoicesMode.Search"/>) or only suggestions
    /// (<see cref="InputChoicesMode.Suggest"/>). Null means search, and is omitted from the configuration file when null. Needs format 4.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InputChoicesMode? Mode { get; set; }

    /// <summary>Returns a deep copy: the arguments are copied.</summary>
    public InputChoicesSpec Clone() => new()
    {
        Program = Program,
        Args = Args is null ? new List<string>() : new List<string>(Args),
        Cwd = Cwd,
        TimeoutSeconds = TimeoutSeconds,
        Mode = Mode,
    };

    /// <summary>A deep copy of an <c>inputChoices</c> dictionary, or null for none.</summary>
    internal static Dictionary<string, InputChoicesSpec>? CopyOf(IReadOnlyDictionary<string, InputChoicesSpec>? choices) =>
        choices is null ? null : choices.ToDictionary(entry => entry.Key, entry => entry.Value.Clone(), StringComparer.Ordinal);
}

/// <summary>String-only enum converter: rejects integer values such as <c>1</c>.</summary>
internal sealed class InputChoicesModeJsonConverter : StrictEnumJsonConverter<InputChoicesMode> { }
