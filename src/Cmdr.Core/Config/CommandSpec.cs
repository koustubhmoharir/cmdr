using System.Text.Json.Serialization;
using Shared.Processes;

namespace Cmdr.Core.Config;

/// <summary>One managed process definition: an item with a <c>program</c>.</summary>
public class CommandSpec : ItemSpec
{
    /// <summary>Executable to launch.</summary>
    public string Program { get; set; } = "";

    /// <summary>Arguments, passed as an argument list (no quoting).</summary>
    public List<string> Args { get; set; } = new();

    /// <summary>Working directory; relative paths resolve against the parent group's effective working directory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cwd { get; set; }

    /// <summary>
    /// Environment overlay. A null value removes the inherited variable.
    /// </summary>
    public Dictionary<string, string?> Env { get; set; } = new();

    /// <summary>Names of environment variables that are secret, as written in the configuration. Null means none. Omitted from the configuration file when null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Secret { get; set; }

    /// <summary>How the process is asked to stop.</summary>
    public StopSpec Stop { get; set; } = new();

    /// <summary>Log file settings.</summary>
    public LogSpec Log { get; set; } = new();

    /// <summary>
    /// Readiness patterns (see <see cref="ReadySpec"/>). Null when the command does not declare any; then it is never
    /// shown as starting or ready. Omitted from the configuration file when null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReadySpec? Ready { get; set; }

    /// <summary>
    /// What happens to processes left running after the leader exits on its own. Defaults to <see cref="LeftoverMode.Track"/>;
    /// the default is not written to the configuration file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public LeftoverMode Leftovers { get; set; } = LeftoverMode.Track;

    /// <summary>
    /// Where the standard input comes from. Defaults to <see cref="StdinMode.Pipe"/>; the default is not written to the
    /// configuration file. <see cref="StdinMode.Console"/> is honoured on Windows only.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public StdinMode Stdin { get; set; } = StdinMode.Pipe;

    /// <summary>
    /// An object of string values written as JSON to the standard input when the command starts, then stdin is closed. Its values may use
    /// the placeholders of the arguments, inputs included. Null means none; omitted from the configuration file when null. Needs format 3,
    /// and the stop method <see cref="StopMethod.Input"/> and <see cref="StdinMode.Console"/> cannot be used with it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? StdinJson { get; set; }

    /// <summary>
    /// Programs that list the values allowed for inputs, by input name, for this command (see <see cref="InputChoicesSpec"/>). Null means none.
    /// Omitted from the configuration file when null. Needs format 4.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, InputChoicesSpec>? InputChoices { get; set; }

    /// <summary>Returns a deep copy: lists, dictionaries and sub-objects are copied.</summary>
    public override CommandSpec Clone() => new()
    {
        Name = Name,
        Description = Description,
        Program = Program,
        Args = new List<string>(Args),
        Cwd = Cwd,
        Env = new Dictionary<string, string?>(Env),
        Secret = Secret is null ? null : new List<string>(Secret),
        Stop = new StopSpec { Method = Stop.Method, Input = Stop.Input },
        Log = new LogSpec { Enabled = Log.Enabled, Path = Log.Path },
        Ready = Ready?.Clone(),
        Leftovers = Leftovers,
        Stdin = Stdin,
        StdinJson = StdinJson is null ? null : new Dictionary<string, string>(StdinJson),
        InputChoices = InputChoicesSpec.CopyOf(InputChoices),
    };
}
