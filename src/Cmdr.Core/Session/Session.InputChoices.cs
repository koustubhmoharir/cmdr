using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Shared.Processes;

namespace Cmdr.Core.Session;

/// <summary>
/// Input choices: which program lists the values of an input (its declaration, see <c>inputChoices</c>), and running those programs.
/// </summary>
/// <remarks>
/// An input's declaration is looked up for the commands that use it: in list order, the first command that uses the input and has a declaration
/// in its chain. The chain is searched innermost first: the command itself, then its groups from the innermost outwards, then its file. The program
/// runs in the environment of the level that declares it, without environment script values, since inputs are asked for before the scripts run.
/// </remarks>
public sealed partial class Session
{
    /// <summary>
    /// True when one of the inputs has a declaration for a command of the list that uses it (see <see cref="RunInputChoicesAsync"/>). Runs nothing.
    /// </summary>
    /// <exception cref="ArgumentNullException">A parameter is null.</exception>
    public bool HasInputChoices(IReadOnlyList<CommandEntry> commands, IEnumerable<string> inputNames)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(inputNames);

        lock (_sync)
        {
            return DeclarationsOf(commands, inputNames).Count > 0;
        }
    }

    /// <summary>
    /// Runs the programs that list the values of the inputs, each input's own declaration, concurrently, each input once. The result has an entry
    /// for each input that has a declaration; an input without one is absent. A program that cannot be launched, or whose run fails, gives a failed
    /// outcome with a message for one line (see <see cref="InputChoicesOutcome"/>). Writes nothing to the commands' outputs.
    /// </summary>
    /// <param name="commands">The commands that the inputs are for.</param>
    /// <param name="inputNames">The names of the inputs, as written in the placeholders.</param>
    /// <param name="cancellationToken">Cancels the programs. The task is then cancelled, and their trees are killed.</param>
    /// <returns>The outcomes, by input name.</returns>
    /// <exception cref="ArgumentNullException">A parameter is null.</exception>
    public Task<IReadOnlyDictionary<string, InputChoicesOutcome>> RunInputChoicesAsync(
        IReadOnlyList<CommandEntry> commands,
        IEnumerable<string> inputNames,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(inputNames);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IReadOnlyDictionary<string, InputChoicesOutcome>>(cancellationToken);
        }

        var pending = new List<PendingChoices>();
        var outcomes = new Dictionary<string, InputChoicesOutcome>(StringComparer.Ordinal);
        lock (_sync)
        {
            foreach ((string name, ChoicesDeclaration declaration) in DeclarationsOf(commands, inputNames))
            {
                try
                {
                    LaunchSpec launch = BuildChoicesLaunch(declaration);
                    TimeSpan timeout = TimeSpan.FromSeconds(declaration.Spec.TimeoutSeconds ?? EnvScriptSpec.DefaultTimeoutSeconds);
                    pending.Add(new PendingChoices(name, launch, timeout, declaration.Spec.Mode == InputChoicesMode.Suggest));
                }
                catch (InvalidOperationException ex)
                {
                    // A cwd or an env value that cannot be expanded: the program cannot be started, which is a failed listing.
                    outcomes[name] = InputChoicesOutcome.Failed($"listing failed: {ex.Message}");
                }
            }
        }

        return RunPendingAsync(pending, outcomes, cancellationToken);
    }

    /// <summary>The declaration of each of the inputs that have one, by input name. Caller holds <c>_sync</c>.</summary>
    private static Dictionary<string, ChoicesDeclaration> DeclarationsOf(IReadOnlyList<CommandEntry> commands, IEnumerable<string> inputNames)
    {
        var found = new Dictionary<string, ChoicesDeclaration>(StringComparer.Ordinal);
        var wanted = new HashSet<string>(inputNames, StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return found;
        }

        foreach (CommandEntry command in commands)
        {
            HashSet<string> used = Placeholders.Requests(LaunchTextsOf(command))
                .Select(request => request.Name)
                .ToHashSet(StringComparer.Ordinal);
            foreach (string name in wanted)
            {
                if (!found.ContainsKey(name) && used.Contains(name) && DeclarationFor(command, name) is { } declaration)
                {
                    found[name] = declaration;
                }
            }
        }

        return found;
    }

    /// <summary>The declaration of an input for a command that uses it: the command's own, then its groups' from the innermost, then its file's.</summary>
    private static ChoicesDeclaration? DeclarationFor(CommandEntry command, string name)
    {
        if (command.Spec.InputChoices is { } own && own.TryGetValue(name, out InputChoicesSpec? spec))
        {
            return new ChoicesDeclaration(spec, command.Source, Group: null, Command: command);
        }

        for (GroupEntry? group = command.Group; group is not null; group = group.Parent)
        {
            if (group.InputChoices is { } groupChoices && groupChoices.TryGetValue(name, out InputChoicesSpec? groupSpec))
            {
                return new ChoicesDeclaration(groupSpec, group.Source, group, Command: null);
            }
        }

        if (command.Source.InputChoices is { } file && file.TryGetValue(name, out InputChoicesSpec? fileSpec))
        {
            return new ChoicesDeclaration(fileSpec, command.Source, Group: null, Command: null);
        }

        return null;
    }

    /// <summary>
    /// The launch of a declaration, in the environment of the level that declares it: a command's launch (its own env included, its directory its
    /// resolved working directory); a group's levels up to and including its own <c>env</c> (its directory its resolved cwd); or the file's levels.
    /// Throws <see cref="InvalidOperationException"/> when a cwd has an unset variable. Caller holds <c>_sync</c>.
    /// </summary>
    private static LaunchSpec BuildChoicesLaunch(ChoicesDeclaration declaration)
    {
        ConfigSource source = declaration.Source;
        IReadOnlyList<EnvLevel> fileLevels = source.EnvLevelsWith(ScriptValues.Empty);
        if (declaration.Command is { } command)
        {
            LaunchSpec launch = CommandLaunch.From(command.Group.SpecChain(), command.Spec, source.Dir, fileLevels);
            return CommandLaunch.ForInputChoices(declaration.Spec, launch.EnvLevels, launch.WorkingDirectory, source.Dir);
        }

        if (declaration.Group is { } group)
        {
            (IReadOnlyList<EnvLevel> levels, string directory) = CommandLaunch.GroupEnvironment(group.SpecChain(), fileLevels, source.Dir);
            return CommandLaunch.ForInputChoices(declaration.Spec, levels, directory, source.Dir);
        }

        return CommandLaunch.ForInputChoices(declaration.Spec, fileLevels, source.Dir, source.Dir);
    }

    /// <summary>Runs the built launches concurrently, and returns their outcomes with the failed ones already known.</summary>
    private async Task<IReadOnlyDictionary<string, InputChoicesOutcome>> RunPendingAsync(
        List<PendingChoices> pending,
        Dictionary<string, InputChoicesOutcome> outcomes,
        CancellationToken cancellationToken)
    {
        InputChoicesOutcome[] results = await Task.WhenAll(pending.Select(item => RunOneAsync(item, cancellationToken))).ConfigureAwait(false);
        for (int i = 0; i < pending.Count; i++)
        {
            outcomes[pending[i].Name] = results[i];
        }

        return outcomes;
    }

    private async Task<InputChoicesOutcome> RunOneAsync(PendingChoices item, CancellationToken cancellationToken)
    {
        InputChoicesResult result = await EnvRunner.RunChoicesAsync(item.Launch, item.Timeout, cancellationToken).ConfigureAwait(false);
        return result.Choices is { } choices
            ? InputChoicesOutcome.Listed(choices, item.Suggest)
            : InputChoicesOutcome.Failed(FailureMessage(result));
    }

    /// <summary>
    /// One line for a failed listing: the reason, then the last non-empty line of the program's standard error in brackets, when it wrote any.
    /// </summary>
    private static string FailureMessage(InputChoicesResult result)
    {
        string error = result.Error ?? "the program failed";
        string? lastStdErrLine = result.StdErr.Split('\n')
            .Select(line => line.Trim())
            .LastOrDefault(line => line.Length > 0);
        return lastStdErrLine is null
            ? $"listing failed: {error}"
            : $"listing failed: {error} ({lastStdErrLine})";
    }

    /// <summary>The declaration of an input: its program, the file it is declared in, and the group or command it is declared at (both null for the file).</summary>
    private sealed record ChoicesDeclaration(InputChoicesSpec Spec, ConfigSource Source, GroupEntry? Group, CommandEntry? Command);

    /// <summary>A program to run for an input: its launch, its timeout, and whether its declaration is in suggest mode.</summary>
    private sealed record PendingChoices(string Name, LaunchSpec Launch, TimeSpan Timeout, bool Suggest);
}
