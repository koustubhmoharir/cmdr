using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Shared.Core;
using Shared.Processes;

namespace Cmdr.Core.Config;

/// <summary>Root of the cmdr configuration file.</summary>
public class CmdrConfig
{
    /// <summary>
    /// Maximum number of nested group levels. A top-level group is level 1, a group inside it level 2, and so on; level
    /// <see cref="MaxGroupDepth"/> is the deepest allowed. Enforced when loading, validating and editing.
    /// </summary>
    public const int MaxGroupDepth = 16;

    /// <summary>
    /// The highest configuration format this cmdr reads (see <see cref="Version"/>). A file of a newer format is refused, asking the
    /// user to upgrade cmdr. Format 2 adds the group mode <see cref="GroupMode.Exclusive"/>. Format 3 adds the command member
    /// <see cref="CommandSpec.StdinJson"/> and the input entries of <c>secret</c> (see <see cref="SecretEntries"/>). Format 4 adds
    /// <see cref="InputChoices"/> (<c>inputChoices</c>) at the top of the file, in groups and in commands.
    /// </summary>
    public const int FormatVersion = 4;

    /// <summary>
    /// The URL of cmdr's configuration schema (<c>schemas/cmdr-config.schema.json</c>, embedded by cfgedit under this URL). A
    /// configuration cmdr creates gets it as its <see cref="Schema"/>.
    /// </summary>
    public const string SchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json";

    /// <summary>
    /// The <c>$schema</c> member: the schema the file refers to, for editors. Kept as it was read, and written first. Null means the
    /// file has none, and then none is written.
    /// </summary>
    [JsonPropertyName("$schema")]
    [JsonPropertyOrder(-1)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Schema { get; set; }

    /// <summary>
    /// The configuration format of the file, written right after <see cref="Schema"/>. Null (omitted) means format 1. A file of a format
    /// newer than <see cref="FormatVersion"/> is refused when it is read. <see cref="ConfigStore.Serialize"/> keeps it, raised to the
    /// format the content needs (see <see cref="NormalizeVersion"/>).
    /// </summary>
    [JsonPropertyName("version")]
    [JsonPropertyOrder(-1)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Version { get; set; }

    /// <summary>
    /// Path of a base file this file imports. The base's groups and settings are loaded as well but not merged with this file's.
    /// A relative path resolves against the directory of this file. Null means no base (see <see cref="ConfigStore.LoadChain"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Base { get; set; }

    /// <summary>
    /// Environment overlay of the whole file, applied before the groups (see <see cref="EnvLevel"/>). Its <c>${cwd}</c> is the folder
    /// of the file. Null means none; null values remove a variable. Omitted from the configuration file when null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string?>? Env { get; set; }

    /// <summary>The file's environment script (see <see cref="EnvScriptSpec"/>). Null means none. Omitted from the configuration file when null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvScriptSpec? EnvScript { get; set; }

    /// <summary>
    /// Names of variables to take from the top-level environment of the base file (see <see cref="Base"/>). Null means none. Only
    /// allowed when <see cref="Base"/> is set. Omitted from the configuration file when null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? BaseEnv { get; set; }

    /// <summary>Names of environment variables that are secret, as written in the configuration. Null means none. Omitted from the configuration file when null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Secret { get; set; }

    /// <summary>
    /// Programs that list the values allowed for inputs, by input name, for every command of the file (see <see cref="InputChoicesSpec"/>).
    /// Null means none. Omitted from the configuration file when null. Needs format 4.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, InputChoicesSpec>? InputChoices { get; set; }

    /// <summary>Maximum number of output lines kept per command in memory.</summary>
    public int BufferLines { get; set; } = 10000;

    /// <summary>
    /// Directory for log files; relative paths resolve against the config directory. Null means <c>logs</c>
    /// (see <see cref="ConfigPaths.ResolveLogsDir"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogsDir { get; set; }

    /// <summary>Top-level groups managed by cmdr, in display order.</summary>
    public List<GroupSpec> Groups { get; set; } = new();

    /// <summary>
    /// Returns human-readable validation errors. An empty list means the configuration is valid.
    /// Loading does not validate; callers (the UI) decide when to check. The messages are those of <see cref="ValidateProblems"/>, in
    /// the same order.
    /// </summary>
    public IReadOnlyList<string> Validate() => ValidateProblems().Select(p => p.Message).ToList();

    /// <summary>
    /// The lowest configuration format the content needs: 4 when <see cref="InputChoices"/> is set at the top, in a group or in a command; otherwise
    /// 3 when a command has <see cref="CommandSpec.StdinJson"/> or a <c>secret</c> list at any level has an input entry; otherwise 2 when a group
    /// at any depth has mode <see cref="GroupMode.Exclusive"/>; otherwise 1.
    /// </summary>
    public int RequiredFormatVersion()
    {
        if (InputChoices is not null || AnyInputChoices(Groups))
        {
            return 4;
        }

        if (SecretEntries.HasInput(Secret) || AnyFormat3(Groups))
        {
            return 3;
        }

        return AnyExclusive(Groups) ? 2 : 1;
    }

    private static bool AnyInputChoices(IEnumerable<ItemSpec> items) => items.Any(item => item switch
    {
        GroupSpec group => group.InputChoices is not null || AnyInputChoices(group.Items),
        CommandSpec command => command.InputChoices is not null,
        _ => false,
    });

    private static bool AnyFormat3(IEnumerable<ItemSpec> items) => items.Any(item => item switch
    {
        GroupSpec group => SecretEntries.HasInput(group.Secret) || AnyFormat3(group.Items),
        CommandSpec command => command.StdinJson is not null || SecretEntries.HasInput(command.Secret),
        _ => false,
    });

    /// <summary>
    /// Raises <see cref="Version"/> to the format the content needs (see <see cref="RequiredFormatVersion"/>) when it declares less. A
    /// version that is high enough is kept as it is, so a file keeps the version written in it (also 1, and also a higher one it no
    /// longer needs); a missing version stays missing while the content needs only format 1. A version below 1 is left for validation
    /// to report.
    /// </summary>
    public void NormalizeVersion()
    {
        int required = RequiredFormatVersion();
        if (Version is { } declared && (declared < 1 || declared >= required))
        {
            return;
        }

        Version = required > 1 ? required : Version;
    }

    private static bool AnyExclusive(IEnumerable<ItemSpec> items) =>
        items.OfType<GroupSpec>().Any(g => g.Mode == GroupMode.Exclusive || AnyExclusive(g.Items));

    /// <summary>
    /// Returns the validation errors as problems, in the order <see cref="Validate"/> reports them. Each problem points (as an RFC 6901
    /// pointer into the configuration's JSON) at the value it is about, or at the item or top-level member when there is no such value.
    /// A duplicate name points at the later occurrence. An empty list means the configuration is valid.
    /// </summary>
    public IReadOnlyList<ConfigCheckProblem> ValidateProblems()
    {
        var errors = new List<ConfigCheckProblem>();

        if (Version is { } version && version < 1)
        {
            errors.Add(Problem("version must be 1 or more.", "/version"));
        }

        if (Base is not null && string.IsNullOrWhiteSpace(Base))
        {
            errors.Add(Problem("base must not be blank.", "/base"));
        }

        if (BufferLines <= 0)
        {
            errors.Add(Problem($"bufferLines must be greater than 0 (got {BufferLines}).", "/bufferLines"));
        }

        ValidateEnvNoNul(Env, "Top level", "/env", errors);
        ValidateEnvPlaceholders(Env, "Top level", "/env", errors);

        if (EnvScript is not null)
        {
            ValidateEnvScript(EnvScript, "envScript", "/envScript", errors);
        }

        ValidateInputChoices(InputChoices, "Top level", "", errors);

        if (BaseEnv is not null)
        {
            if (string.IsNullOrWhiteSpace(Base))
            {
                errors.Add(Problem("baseEnv needs base.", "/baseEnv"));
            }

            ValidateEnvNames(BaseEnv, "baseEnv", "/baseEnv", errors);
        }

        ValidateEnvNames(Secret, "secret", "/secret", errors, allowInputs: true);

        for (int g = 0; g < Groups.Count; g++)
        {
            GroupSpec group = Groups[g];
            string label = TopLevelLabel(group, g);
            string groupPointer = JsonPointers.Append("/groups", g);

            if (string.IsNullOrWhiteSpace(group.Name))
            {
                errors.Add(Problem($"{label}: name must not be blank.", JsonPointers.Append(groupPointer, "name")));
            }

            ValidateGroupStrings(group, label, groupPointer, errors);
            ValidateItems(group, label, groupPointer, level: 1, errors);
        }

        if ((Version ?? 1) < 2)
        {
            ValidateExclusiveNeedsVersion(Groups, parentPath: null, "/groups", errors);
        }

        if ((Version ?? 1) < 3)
        {
            ValidateInputSecretsNeedVersion(Secret, "Top level", "/secret", errors);
            ValidateFormat3Needs(Groups, parentPath: null, "/groups", errors);
        }

        if ((Version ?? 1) < 4)
        {
            ValidateInputChoicesNeedVersion(InputChoices, "Top level", "/inputChoices", errors);
            ValidateFormat4Needs(Groups, parentPath: null, "/groups", errors);
        }

        foreach (KeyValuePair<string, List<int>> dup in FindDuplicates(Groups.Select(g => g.Name)))
        {
            errors.Add(Problem(
                $"Duplicate group name '{dup.Key}' (groups {FormatPositions(dup.Value)}).",
                JsonPointers.Append(JsonPointers.Append("/groups", SecondOccurrence(dup.Value)), "name")));
        }

        return errors;
    }

    /// <summary>
    /// Reports each group, at any depth, whose mode is <see cref="GroupMode.Exclusive"/> when the file is older than format 2. Names
    /// a group by its path (<c>a › b</c>, a blank name as <c>#n</c>) and points at its <c>mode</c> member. <paramref name="itemsPointer"/>
    /// is the pointer of the list of <paramref name="items"/>; <paramref name="parentPath"/> is the path of their parent, or null at the top.
    /// </summary>
    private static void ValidateExclusiveNeedsVersion(
        IEnumerable<ItemSpec> items, string? parentPath, string itemsPointer, List<ConfigCheckProblem> errors)
    {
        int index = 0;
        foreach (ItemSpec item in items)
        {
            if (item is GroupSpec group)
            {
                string name = string.IsNullOrWhiteSpace(group.Name) ? $"#{index + 1}" : group.Name;
                string path = parentPath is null ? name : $"{parentPath} › {name}";
                string itemPointer = JsonPointers.Append(itemsPointer, index);

                if (group.Mode == GroupMode.Exclusive)
                {
                    errors.Add(Problem(
                        $"Group '{path}' uses mode 'exclusive', which needs \"version\": 2 at the top of the file.",
                        JsonPointers.Append(itemPointer, "mode")));
                }

                ValidateExclusiveNeedsVersion(group.Items, path, JsonPointers.Append(itemPointer, "items"), errors);
            }

            index++;
        }
    }

    /// <summary>
    /// Reports what a file older than format 3 cannot have: each command's <c>stdinJson</c> and each input entry of a <c>secret</c> list, at any
    /// depth. <paramref name="parentPath"/> and <paramref name="itemsPointer"/> are as for <see cref="ValidateExclusiveNeedsVersion"/>.
    /// </summary>
    private static void ValidateFormat3Needs(
        IEnumerable<ItemSpec> items, string? parentPath, string itemsPointer, List<ConfigCheckProblem> errors)
    {
        int index = 0;
        foreach (ItemSpec item in items)
        {
            string name = string.IsNullOrWhiteSpace(item.Name) ? $"#{index + 1}" : item.Name;
            string path = parentPath is null ? name : $"{parentPath} › {name}";
            string itemPointer = JsonPointers.Append(itemsPointer, index);

            switch (item)
            {
                case GroupSpec group:
                    ValidateInputSecretsNeedVersion(group.Secret, $"Group '{path}'", JsonPointers.Append(itemPointer, "secret"), errors);
                    ValidateFormat3Needs(group.Items, path, JsonPointers.Append(itemPointer, "items"), errors);
                    break;

                case CommandSpec command:
                    if (command.StdinJson is not null)
                    {
                        errors.Add(Problem(
                            $"Command '{path}' uses 'stdinJson', which needs \"version\": 3 at the top of the file.",
                            JsonPointers.Append(itemPointer, "stdinJson")));
                    }

                    ValidateInputSecretsNeedVersion(command.Secret, $"Command '{path}'", JsonPointers.Append(itemPointer, "secret"), errors);
                    break;
            }

            index++;
        }
    }

    /// <summary>
    /// Reports each input entry (<c>input:NAME</c>) of a <c>secret</c> list, which needs format 3. <paramref name="subject"/> names the owner of the
    /// list in the message, e.g. <c>Group 'a'</c>; each problem points at its entry.
    /// </summary>
    private static void ValidateInputSecretsNeedVersion(IReadOnlyList<string>? secret, string subject, string listPointer, List<ConfigCheckProblem> errors)
    {
        if (secret is null)
        {
            return;
        }

        for (int i = 0; i < secret.Count; i++)
        {
            if (SecretEntries.IsInput(secret[i]))
            {
                errors.Add(Problem(
                    $"{subject} declares the secret input '{SecretEntries.InputName(secret[i])}', which needs \"version\": 3 at the top of the file.",
                    JsonPointers.Append(listPointer, i)));
            }
        }
    }

    /// <summary>
    /// Reports each group and command, at any depth, that has <c>inputChoices</c> when the file is older than format 4. <paramref name="parentPath"/>
    /// and <paramref name="itemsPointer"/> are as for <see cref="ValidateExclusiveNeedsVersion"/>.
    /// </summary>
    private static void ValidateFormat4Needs(
        IEnumerable<ItemSpec> items, string? parentPath, string itemsPointer, List<ConfigCheckProblem> errors)
    {
        int index = 0;
        foreach (ItemSpec item in items)
        {
            string name = string.IsNullOrWhiteSpace(item.Name) ? $"#{index + 1}" : item.Name;
            string path = parentPath is null ? name : $"{parentPath} › {name}";
            string itemPointer = JsonPointers.Append(itemsPointer, index);

            switch (item)
            {
                case GroupSpec group:
                    ValidateInputChoicesNeedVersion(group.InputChoices, $"Group '{path}'", JsonPointers.Append(itemPointer, "inputChoices"), errors);
                    ValidateFormat4Needs(group.Items, path, JsonPointers.Append(itemPointer, "items"), errors);
                    break;

                case CommandSpec command:
                    ValidateInputChoicesNeedVersion(command.InputChoices, $"Command '{path}'", JsonPointers.Append(itemPointer, "inputChoices"), errors);
                    break;
            }

            index++;
        }
    }

    /// <summary>
    /// Reports an <c>inputChoices</c> member, which needs format 4. <paramref name="subject"/> names its owner in the message, e.g. <c>Group 'a'</c>
    /// or <c>Top level</c>; <paramref name="pointer"/> is the member's pointer.
    /// </summary>
    private static void ValidateInputChoicesNeedVersion(
        Dictionary<string, InputChoicesSpec>? choices, string subject, string pointer, List<ConfigCheckProblem> errors)
    {
        if (choices is not null)
        {
            errors.Add(Problem($"{subject} uses 'inputChoices', which needs \"version\": 4 at the top of the file.", pointer));
        }
    }

    /// <summary>
    /// Checks an <c>inputChoices</c> member of a file, a group or a command: each key must be an input name, and each value must be a valid
    /// program (see <see cref="ValidateProcessFields"/>, where inputs may not be used in the arguments or the cwd). <paramref name="label"/>
    /// labels the owner, and <paramref name="ownerPointer"/> is the pointer of the owner (the member is at its <c>inputChoices</c>).
    /// </summary>
    private static void ValidateInputChoices(
        Dictionary<string, InputChoicesSpec>? choices, string label, string ownerPointer, List<ConfigCheckProblem> errors)
    {
        if (choices is null)
        {
            return;
        }

        string choicesPointer = JsonPointers.Append(ownerPointer, "inputChoices");
        foreach (KeyValuePair<string, InputChoicesSpec> entry in choices)
        {
            string name = entry.Key.Replace('\0', '?');
            string entryPointer = JsonPointers.Append(choicesPointer, entry.Key);
            if (!Placeholders.IsInputName(entry.Key))
            {
                errors.Add(Problem($"{label}: inputChoices '{name}' is not a valid input name.", entryPointer, onKey: true));
            }

            // A null value is refused when the file is loaded, so it is only reported for a configuration built in code.
            if (entry.Value is null)
            {
                errors.Add(Problem($"{label}: inputChoices '{name}' must be an object, not null.", entryPointer));
                continue;
            }

            ValidateProcessFields(
                entry.Value.Program,
                entry.Value.Args,
                entry.Value.Cwd,
                entry.Value.TimeoutSeconds,
                $"{label}: inputChoices '{name}'",
                entryPointer,
                errors,
                allowInputs: false);
        }
    }

    /// <summary>
    /// Validates the items of <paramref name="parent"/> and, recursively, of its nested groups. <paramref name="parentLabel"/>
    /// identifies the parent in messages, e.g. <c>Group 'go-apps' › 'nav'</c>. <paramref name="parentPointer"/> is the pointer of the
    /// parent group. <paramref name="level"/> is the nesting level of <paramref name="parent"/> (1 for a top-level group). A nested group
    /// deeper than <see cref="MaxGroupDepth"/> is reported once and not validated further.
    /// </summary>
    private static void ValidateItems(GroupSpec parent, string parentLabel, string parentPointer, int level, List<ConfigCheckProblem> errors)
    {
        string itemsPointer = JsonPointers.Append(parentPointer, "items");
        for (int i = 0; i < parent.Items.Count; i++)
        {
            ItemSpec item = parent.Items[i];
            string label = $"{parentLabel} › {DescribeItem(item, i)}";
            string itemPointer = JsonPointers.Append(itemsPointer, i);

            if (string.IsNullOrWhiteSpace(item.Name))
            {
                errors.Add(Problem($"{label}: name must not be blank.", JsonPointers.Append(itemPointer, "name")));
            }

            switch (item)
            {
                case CommandSpec cmd:
                    if (string.IsNullOrWhiteSpace(cmd.Program))
                    {
                        errors.Add(Problem($"{label}: program must not be blank.", JsonPointers.Append(itemPointer, "program")));
                    }

                    if (cmd.Stop.Method == StopMethod.Input && string.IsNullOrEmpty(cmd.Stop.Input))
                    {
                        // A null input is not written, so its stop member is the nearest value that exists.
                        string stopPointer = JsonPointers.Append(itemPointer, "stop");
                        string inputPointer = cmd.Stop.Input is null ? stopPointer : JsonPointers.Append(stopPointer, "input");
                        errors.Add(Problem($"{label}: stop.input must not be empty when stop.method is 'input'.", inputPointer));
                    }

                    if (cmd.Stdin == StdinMode.Console && cmd.Stop.Method == StopMethod.Input)
                    {
                        // Neither value is wrong on its own, and no single member is named by the rule, so the command is the subject.
                        errors.Add(Problem(
                            $"{label}: stop.method 'input' needs stdin 'pipe' (there is nothing to write the stop input to).",
                            itemPointer));
                    }

                    string argsPointer = JsonPointers.Append(itemPointer, "args");
                    for (int a = 0; a < cmd.Args.Count; a++)
                    {
                        foreach (string error in Placeholders.Errors(cmd.Args[a]))
                        {
                            errors.Add(Problem($"{label}: argument {a + 1}: {error}", JsonPointers.Append(argsPointer, a)));
                        }
                    }

                    ValidateCommandStrings(cmd, label, itemPointer, errors);
                    ValidateStdinJson(cmd, label, itemPointer, errors);
                    ValidateInputChoices(cmd.InputChoices, label, itemPointer, errors);
                    ValidateEnvNames(cmd.Secret, $"{label}: secret", JsonPointers.Append(itemPointer, "secret"), errors, allowInputs: true);

                    if (cmd.Ready is not null)
                    {
                        ValidateReady(cmd.Ready, label, JsonPointers.Append(itemPointer, "ready"), errors);
                    }

                    break;

                case GroupSpec child:
                    if (level + 1 > MaxGroupDepth)
                    {
                        errors.Add(Problem($"{label}: groups can be nested at most {MaxGroupDepth} levels deep.", itemPointer));
                    }
                    else
                    {
                        ValidateGroupStrings(child, label, itemPointer, errors);
                        ValidateItems(child, label, itemPointer, level + 1, errors);
                    }

                    break;
            }
        }

        // Commands and groups share one namespace among siblings.
        foreach (KeyValuePair<string, List<int>> dup in FindDuplicates(parent.Items.Select(i => i.Name)))
        {
            errors.Add(Problem(
                $"{parentLabel}: duplicate name '{dup.Key}' (items {FormatPositions(dup.Value)}).",
                JsonPointers.Append(JsonPointers.Append(itemsPointer, SecondOccurrence(dup.Value)), "name")));
        }
    }

    /// <summary>
    /// Checks the strings a command hands to the launch for NUL characters: a NUL would silently truncate the Windows command
    /// line and cannot be passed on Linux either. Covers the program, each argument, cwd (see <see cref="ValidateCwd"/>), each env
    /// name and value, the stop input and the log path. Arguments are numbered from 1. <paramref name="pointer"/> is the command's.
    /// </summary>
    private static void ValidateCommandStrings(CommandSpec cmd, string label, string pointer, List<ConfigCheckProblem> errors)
    {
        ValidateNoNul(cmd.Program, $"{label}: program", JsonPointers.Append(pointer, "program"), errors);
        string argsPointer = JsonPointers.Append(pointer, "args");
        for (int a = 0; a < cmd.Args.Count; a++)
        {
            ValidateNoNul(cmd.Args[a], $"{label}: argument {a + 1}", JsonPointers.Append(argsPointer, a), errors);
        }

        ValidateCwd(cmd.Cwd, label, pointer, errors);
        ValidateEnvNoNul(cmd.Env, label, JsonPointers.Append(pointer, "env"), errors);
        ValidateEnvPlaceholders(cmd.Env, label, JsonPointers.Append(pointer, "env"), errors);
        ValidateNoNul(cmd.Stop.Input, $"{label}: stop.input", JsonPointers.Append(JsonPointers.Append(pointer, "stop"), "input"), errors);
        ValidateNoNul(cmd.Log.Path, $"{label}: log.path", JsonPointers.Append(JsonPointers.Append(pointer, "log"), "path"), errors);
    }

    /// <summary>Checks a group's launch strings (cwd and env), which its commands inherit. See <see cref="ValidateCommandStrings"/>.</summary>
    private static void ValidateGroupStrings(GroupSpec group, string label, string pointer, List<ConfigCheckProblem> errors)
    {
        ValidateCwd(group.Cwd, label, pointer, errors);
        ValidateEnvNoNul(group.Env, label, JsonPointers.Append(pointer, "env"), errors);
        ValidateEnvPlaceholders(group.Env, label, JsonPointers.Append(pointer, "env"), errors);

        if (group.EnvScript is not null)
        {
            ValidateEnvScript(group.EnvScript, $"{label}: envScript", JsonPointers.Append(pointer, "envScript"), errors);
        }

        ValidateEnvNames(group.Secret, $"{label}: secret", JsonPointers.Append(pointer, "secret"), errors, allowInputs: true);
        ValidateInputChoices(group.InputChoices, label, pointer, errors);
    }

    /// <summary>
    /// Checks a command's <c>stdinJson</c>: each value must be a valid placeholder text (see <see cref="Placeholders.Errors"/>), and the command
    /// must not use the stop method <c>input</c> or the console stdin, since both need the standard input for other things. Each problem points
    /// at the member, or at the value for a placeholder problem. <paramref name="pointer"/> is the command's.
    /// </summary>
    private static void ValidateStdinJson(CommandSpec cmd, string label, string pointer, List<ConfigCheckProblem> errors)
    {
        if (cmd.StdinJson is null)
        {
            return;
        }

        string jsonPointer = JsonPointers.Append(pointer, "stdinJson");
        foreach (KeyValuePair<string, string> member in cmd.StdinJson)
        {
            string memberPointer = JsonPointers.Append(jsonPointer, member.Key);
            string name = member.Key.Replace('\0', '?');
            if (member.Value is null)
            {
                errors.Add(Problem($"{label}: stdinJson '{name}' must be a string, not null.", memberPointer));
                continue;
            }

            foreach (string error in Placeholders.Errors(member.Value))
            {
                errors.Add(Problem($"{label}: stdinJson '{name}': {error}", memberPointer));
            }
        }

        if (cmd.Stop.Method == StopMethod.Input)
        {
            errors.Add(Problem($"{label}: stdinJson cannot be used with the stop method 'input', which writes to stdin.", jsonPointer));
        }

        if (cmd.Stdin == StdinMode.Console)
        {
            errors.Add(Problem($"{label}: stdinJson needs stdin 'pipe'.", jsonPointer));
        }
    }

    /// <summary>
    /// Checks an environment script: the program must not be blank, the program and each argument must not contain NUL, each argument
    /// must be a valid placeholder text (see <see cref="Placeholders.Errors"/>), the cwd must be valid (see <see cref="ValidateCwd"/>), and
    /// the timeout must be greater than 0 when set. Arguments are numbered from 1. <paramref name="pointer"/> is the script's.
    /// </summary>
    private static void ValidateEnvScript(EnvScriptSpec script, string label, string pointer, List<ConfigCheckProblem> errors) =>
        ValidateProcessFields(script.Program, script.Args, script.Cwd, script.TimeoutSeconds, label, pointer, errors, allowInputs: true);

    /// <summary>
    /// Checks the fields of a program that cmdr runs for its own purposes (an environment script, or an input choices program): the program must not
    /// be blank and must not contain NUL, each argument must be a string without NUL and with well-formed placeholders, the cwd must be valid (see
    /// <see cref="ValidateCwd"/>), and the timeout must be greater than 0 when set. With <paramref name="allowInputs"/> false, an argument may not
    /// use an input placeholder; the list is reported once. Arguments are numbered from 1. <paramref name="pointer"/> is the program's owner.
    /// </summary>
    private static void ValidateProcessFields(
        string program,
        IReadOnlyList<string?>? args,
        string? cwd,
        int? timeoutSeconds,
        string label,
        string pointer,
        List<ConfigCheckProblem> errors,
        bool allowInputs)
    {
        if (string.IsNullOrWhiteSpace(program))
        {
            errors.Add(Problem($"{label}: program must not be blank.", JsonPointers.Append(pointer, "program")));
        }

        ValidateNoNul(program, $"{label}: program", JsonPointers.Append(pointer, "program"), errors);
        IReadOnlyList<string?> list = args ?? new List<string?>();
        string argsPointer = JsonPointers.Append(pointer, "args");
        bool usesInput = false;
        for (int a = 0; a < list.Count; a++)
        {
            string? arg = list[a];
            if (arg is null)
            {
                errors.Add(Problem($"{label}: argument {a + 1} must be a string, not null.", JsonPointers.Append(argsPointer, a)));
                continue;
            }

            ValidateNoNul(arg, $"{label}: argument {a + 1}", JsonPointers.Append(argsPointer, a), errors);
            foreach (string error in Placeholders.Errors(arg))
            {
                errors.Add(Problem($"{label}: argument {a + 1}: {error}", JsonPointers.Append(argsPointer, a)));
            }

            usesInput |= Placeholders.Requests(new[] { arg }).Count > 0;
        }

        if (!allowInputs && usesInput)
        {
            errors.Add(Problem($"{label}: args cannot use inputs.", argsPointer));
        }

        ValidateCwd(cwd, label, pointer, errors);

        if (timeoutSeconds is { } timeout && timeout <= 0)
        {
            errors.Add(Problem($"{label}: timeoutSeconds must be greater than 0 (got {timeout}).", JsonPointers.Append(pointer, "timeoutSeconds")));
        }
    }

    /// <summary>
    /// The errors of a list of environment variable names (the <c>baseEnv</c> or <c>secret</c> rule, see the configuration check), each
    /// labelled with <paramref name="label"/>. Empty when the names are valid. For the editing dialogs, which check names before they
    /// build a configuration.
    /// </summary>
    public static IReadOnlyList<string> EnvNameErrors(IReadOnlyList<string>? names, string label)
    {
        var errors = new List<ConfigCheckProblem>();
        ValidateEnvNames(names, label, string.Empty, errors);
        return errors.Select(p => p.Message).ToList();
    }

    /// <summary>
    /// The errors of a <c>secret</c> list, as the configuration check reports them: environment variable names as for
    /// <see cref="EnvNameErrors"/>, and <c>input:NAME</c> entries whose NAME must be a valid input name (see <see cref="SecretEntries"/>).
    /// Each is labelled with <paramref name="label"/>. Empty when the entries are valid. For the editing dialogs.
    /// </summary>
    public static IReadOnlyList<string> SecretNameErrors(IReadOnlyList<string>? names, string label)
    {
        var errors = new List<ConfigCheckProblem>();
        ValidateEnvNames(names, label, string.Empty, errors, allowInputs: true);
        return errors.Select(p => p.Message).ToList();
    }

    /// <summary>
    /// Checks a list of environment variable names (<c>baseEnv</c> or <c>secret</c>): each must be a valid name (see
    /// <see cref="Placeholders.IsEnvName"/>), and no name may occur twice. Duplicates are exact (case-sensitive), as on Linux.
    /// With <paramref name="allowInputs"/> (a <c>secret</c> list), an entry <c>input:NAME</c> is also accepted when NAME is a valid input name
    /// (see <see cref="SecretEntries"/>). <paramref name="listPointer"/> is the pointer of the list; an element points at its index, a duplicate at its second occurrence.
    /// </summary>
    private static void ValidateEnvNames(
        IReadOnlyList<string>? names, string label, string listPointer, List<ConfigCheckProblem> errors, bool allowInputs = false)
    {
        if (names is null)
        {
            return;
        }

        var positions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var order = new List<string>();
        for (int i = 0; i < names.Count; i++)
        {
            string? name = names[i];
            if (allowInputs && SecretEntries.IsInput(name))
            {
                if (!Placeholders.IsInputName(SecretEntries.InputName(name)))
                {
                    errors.Add(Problem(
                        $"{label}: name '{name.Replace('\0', '?')}' is not a valid input name.",
                        JsonPointers.Append(listPointer, i)));
                    continue;
                }
            }
            else if (name is null || !Placeholders.IsEnvName(name))
            {
                errors.Add(Problem(
                    $"{label}: name '{(name ?? string.Empty).Replace('\0', '?')}' is not a valid environment variable name.",
                    JsonPointers.Append(listPointer, i)));
                continue;
            }

            if (!positions.TryGetValue(name, out List<int>? list))
            {
                list = new List<int>();
                positions[name] = list;
                order.Add(name);
            }

            list.Add(i + 1);
        }

        foreach (string name in order.Where(n => positions[n].Count > 1))
        {
            errors.Add(Problem(
                $"{label}: duplicate name '{name}' ({FormatPositions(positions[name])}).",
                JsonPointers.Append(listPointer, SecondOccurrence(positions[name]))));
        }
    }

    /// <summary>
    /// Checks the placeholders of each env value: malformed ones (see <see cref="Placeholders.Errors"/>). Null values (which remove a
    /// variable) are not checked. Each problem points at its entry (<paramref name="envPointer"/> plus the name).
    /// </summary>
    private static void ValidateEnvPlaceholders(Dictionary<string, string?>? env, string label, string envPointer, List<ConfigCheckProblem> errors)
    {
        if (env is null)
        {
            return;
        }

        foreach (KeyValuePair<string, string?> entry in env)
        {
            if (entry.Value is null)
            {
                continue;
            }

            string name = entry.Key.Replace('\0', '?');
            foreach (string error in Placeholders.Errors(entry.Value))
            {
                errors.Add(Problem($"{label}: env '{name}': {error}", JsonPointers.Append(envPointer, entry.Key)));
            }
        }
    }

    // A NUL in an env name is reported on the key; a NUL in a value on its entry.
    private static void ValidateEnvNoNul(Dictionary<string, string?>? env, string label, string envPointer, List<ConfigCheckProblem> errors)
    {
        if (env is null)
        {
            return;
        }

        foreach (KeyValuePair<string, string?> entry in env)
        {
            ValidateNoNul(
                entry.Key,
                $"{label}: env name '{entry.Key.Replace('\0', '?')}'",
                JsonPointers.Append(envPointer, entry.Key),
                errors,
                onKey: true);
            ValidateNoNul(
                entry.Value,
                $"{label}: env '{entry.Key.Replace('\0', '?')}' value",
                JsonPointers.Append(envPointer, entry.Key),
                errors);
        }
    }

    /// <summary>
    /// Checks a working directory (of a command, group or environment script): no NUL character, well-formed placeholders (see
    /// <see cref="Placeholders.Errors"/>), and no <c>${cwd}</c> or input placeholder: <c>${cwd}</c> would refer to the directory being
    /// resolved, and inputs are not known when it is. A cwd may use <c>${env:NAME}</c>, <c>${configDir}</c>, <c>${pathsep}</c> and <c>$${</c>.
    /// <paramref name="pointer"/> is the pointer of the object that has the cwd member.
    /// </summary>
    private static void ValidateCwd(string? cwd, string label, string pointer, List<ConfigCheckProblem> errors)
    {
        string cwdPointer = JsonPointers.Append(pointer, "cwd");
        ValidateNoNul(cwd, $"{label}: cwd", cwdPointer, errors);
        if (cwd is null)
        {
            return;
        }

        foreach (string error in Placeholders.Errors(cwd))
        {
            errors.Add(Problem($"{label}: cwd: {error}", cwdPointer));
        }

        if (Placeholders.BuiltInNames(cwd).Contains("cwd"))
        {
            errors.Add(Problem($"{label}: cwd: ${{cwd}} is not allowed in cwd", cwdPointer));
        }

        foreach (InputRequest request in Placeholders.Requests(new[] { cwd }))
        {
            errors.Add(Problem($"{label}: cwd: ${{input:{request.Name}}} is not allowed in cwd", cwdPointer));
        }
    }

    /// <summary>Adds <c>{subject} contains a NUL character.</c> when <paramref name="value"/> contains one.</summary>
    private static void ValidateNoNul(string? value, string subject, string pointer, List<ConfigCheckProblem> errors, bool onKey = false)
    {
        if (value is not null && value.Contains('\0'))
        {
            errors.Add(Problem($"{subject} contains a NUL character.", pointer, onKey));
        }
    }

    /// <summary>Checks the readiness patterns of a command: each must be a valid, non-blank regular expression.</summary>
    private static void ValidateReady(ReadySpec ready, string label, string readyPointer, List<ConfigCheckProblem> errors)
    {
        string patternPointer = JsonPointers.Append(readyPointer, "pattern");
        if (string.IsNullOrWhiteSpace(ready.Pattern))
        {
            errors.Add(Problem($"{label}: ready.pattern must not be blank.", patternPointer));
        }
        else if (!IsValidRegex(ready.Pattern))
        {
            errors.Add(Problem($"{label}: ready.pattern is not a valid regular expression: '{ready.Pattern}'.", patternPointer));
        }

        if (ready.Busy is not null)
        {
            string busyPointer = JsonPointers.Append(readyPointer, "busy");
            if (string.IsNullOrWhiteSpace(ready.Busy))
            {
                errors.Add(Problem($"{label}: ready.busy must not be blank (omit it instead).", busyPointer));
            }
            else if (!IsValidRegex(ready.Busy))
            {
                errors.Add(Problem($"{label}: ready.busy is not a valid regular expression: '{ready.Busy}'.", busyPointer));
            }
        }
    }

    private static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Finds names that occur more than once (case-insensitive), keyed by the first spelling seen,
    /// with 1-based positions. Blank names are reported elsewhere and are ignored here.
    /// </summary>
    private static Dictionary<string, List<int>> FindDuplicates(IEnumerable<string> names)
    {
        var byName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        int position = 0;
        foreach (string name in names)
        {
            position++;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (!byName.TryGetValue(name, out List<int>? positions))
            {
                positions = new List<int>();
                byName[name] = positions;
            }

            positions.Add(position);
        }

        return byName.Where(e => e.Value.Count > 1).ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static string FormatPositions(List<int> positions) =>
        string.Join(", ", positions.Select(p => $"#{p}"));

    // The zero-based index of the second occurrence of a duplicated name, given its 1-based positions (a duplicate is reported at its later occurrence).
    private static int SecondOccurrence(List<int> positions) => positions[1] - 1;

    private static ConfigCheckProblem Problem(string message, string pointer, bool onKey = false) =>
        new(ConfigCheckSeverity.Error, message, pointer, onKey);

    /// <summary>
    /// Labels a top-level group in messages: <c>Group 'name'</c>, or <c>Group #n</c> when the name is blank, where n is the
    /// 1-based position of the group in its file.
    /// </summary>
    internal static string TopLevelLabel(GroupSpec group, int index) =>
        string.IsNullOrWhiteSpace(group.Name) ? $"Group #{index + 1}" : $"Group '{group.Name}'";

    /// <summary>Describes a nested item by its name, or by its 1-based position when the name is blank.</summary>
    internal static string DescribeItem(ItemSpec item, int index) => (item, string.IsNullOrWhiteSpace(item.Name)) switch
    {
        (GroupSpec, true) => $"#{index + 1}",
        (GroupSpec, false) => $"'{item.Name}'",
        (_, true) => $"command #{index + 1}",
        (_, false) => $"command '{item.Name}'",
    };
}
