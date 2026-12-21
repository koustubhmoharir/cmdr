using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Shared.Processes;

namespace Cmdr.Core.Session;

public sealed partial class Session
{
    /// <summary>
    /// Enter on command rows: if any target is stopping or exited with leftover processes, force-kills those and starts nothing.
    /// Otherwise starts the targets that can start: parallel groups start each command now; sequential groups start a
    /// sequence of them in file order. The targets must be distinct commands in file order; running commands are left alone.
    /// </summary>
    /// <param name="inputs">Values for the input placeholders of the started commands. Null means no values.</param>
    /// <param name="scripts">
    /// The environment script values (see <see cref="PrepareEnvAsync"/>) the started commands see. Null means no values; a started
    /// command whose script has no values does not start.
    /// </param>
    /// <returns>A message when something was not done, otherwise null.</returns>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public string? Activate(IReadOnlyList<CommandEntry> targets, IReadOnlyDictionary<string, string>? inputs = null, ScriptValues? scripts = null) =>
        Activate(PrepareActivate(targets), inputs, scripts);

    /// <summary>
    /// Decides what Enter on these command rows does, as <see cref="Activate(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?)"/>
    /// would, and the inputs it needs. If any target is stopping or has leftover processes, the decision is to kill those; otherwise
    /// it is to start the targets that can start now. Nothing is stopped, started or killed here.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public PreparedActivation PrepareActivate(IReadOnlyList<CommandEntry> targets)
    {
        lock (_sync)
        {
            EnsureRunMode();
        }

        return PlanActivate(targets);
    }

    /// <summary><see cref="PrepareActivate(IReadOnlyList{CommandEntry})"/> without the mode check, for the input queries, which work in both modes.</summary>
    private PreparedActivation PlanActivate(IReadOnlyList<CommandEntry> targets)
    {
        GroupEntry? group = GroupOf(targets);
        if (group is null)
        {
            return new PreparedActivation(this, null, isGroup: false, Array.Empty<CommandEntry>(), Array.Empty<CommandEntry>(), Array.Empty<CommandEntry>(), NoRequests);
        }

        List<CommandEntry> killable = targets.Where(IsKillable).ToList();
        if (killable.Count > 0)
        {
            return new PreparedActivation(this, group, isGroup: false, targets.ToList(), killable, Array.Empty<CommandEntry>(), NoRequests);
        }

        List<CommandEntry> startable = targets.Where(e => e.Process.CanStart).ToList();
        if (startable.Count == 0)
        {
            return new PreparedActivation(this, group, isGroup: false, targets.ToList(), Array.Empty<CommandEntry>(), startable, NoRequests);
        }

        bool refused;
        lock (_sync)
        {
            refused = CommandsRefusal(group, startable) is not null;
        }

        IReadOnlyList<InputRequest> requests = refused ? NoRequests : RequestsFor(startable);
        return new PreparedActivation(this, group, isGroup: false, targets.ToList(), Array.Empty<CommandEntry>(), startable, requests, refused);
    }

    /// <summary>
    /// Carries out what <paramref name="prepared"/> decided, with the input values for it. A kill decision force-kills the commands
    /// that were killable when it was prepared, if they still are, and starts nothing. A start decision starts only the commands it
    /// named that can still start: commands that became startable since then are not started, and their inputs are not needed.
    /// Refusals (a running sequence, a busy command, a command of a sequential group still running) are checked now, as
    /// <see cref="Activate(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?)"/> does.
    /// </summary>
    /// <param name="inputs">Values for the input placeholders of the started commands. Null means no values.</param>
    /// <param name="scripts">The environment script values the started commands see. Null means no values.</param>
    /// <returns>A message when something was not done, otherwise null.</returns>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The prepared activation was made by another session, or its targets or group have since been removed.</exception>
    public string? Activate(PreparedActivation prepared, IReadOnlyDictionary<string, string>? inputs = null, ScriptValues? scripts = null)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        lock (_sync)
        {
            EnsureRunMode();
        }

        if (!ReferenceEquals(prepared.Owner, this))
        {
            throw new ArgumentException("The prepared activation was made by another session.", nameof(prepared));
        }

        // Killing takes precedence: what was killable when Enter was pressed is killed, and nothing starts.
        if (prepared.Killable.Count > 0)
        {
            foreach (CommandEntry entry in prepared.Killable)
            {
                if (IsKillable(entry))
                {
                    entry.Process.ForceKill();
                }
            }

            return null;
        }

        if (prepared.IsGroup)
        {
            GroupEntry group = prepared.Group!;
            EnsureOwned(group);
            if (prepared.Startable.Count == 0)
            {
                bool exclusive;
                lock (_sync)
                {
                    exclusive = group.Mode == GroupMode.Exclusive;
                }

                return exclusive ? $"Group '{group.Name}' is exclusive: start one of its items." : null;
            }

            return StartGroup(group, FreezeLaunch(inputs, scripts), only: new HashSet<CommandEntry>(prepared.Startable));
        }

        GroupEntry? targetsGroup = GroupOf(prepared.Targets);
        if (targetsGroup is null)
        {
            return null;
        }

        List<CommandEntry> startableNow = prepared.Startable.Where(e => e.Process.CanStart).ToList();
        if (startableNow.Count == 0)
        {
            return null;
        }

        return StartCommands(targetsGroup, startableNow, FreezeLaunch(inputs, scripts));
    }

    /// <summary>
    /// Enter on a group: if anything below it is stopping or has leftover processes, force-kills those and starts nothing.
    /// Otherwise runs the group: a sequential group runs its startable items in order (sub-groups as sub-runs); a parallel
    /// group starts its startable commands now and its sequential sub-groups as runs, and tracks nothing itself. Items that
    /// cannot start are skipped, and groups left with nothing to start are dropped. An exclusive group cannot run as a whole: the
    /// commands under one (from their group up to the group run) are left out, so Enter on an exclusive group starts nothing and
    /// reports that (see <see cref="Activate(PreparedActivation, IReadOnlyDictionary{string, string}?, ScriptValues?)"/>).
    /// </summary>
    /// <param name="inputs">Values for the input placeholders of the started commands. Null means no values.</param>
    /// <param name="scripts">The environment script values the started commands see. Null means no values.</param>
    /// <returns>
    /// A message when the group could not be started because it overlaps a running sequence, or a sequential group at or above a
    /// part of it has a command that is still running or stopping, or an exclusive group has another active item; the message
    /// "is exclusive" when the group is exclusive and has nothing to start; otherwise null.
    /// </returns>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public string? Activate(GroupEntry group, IReadOnlyDictionary<string, string>? inputs = null, ScriptValues? scripts = null) =>
        Activate(PrepareActivate(group), inputs, scripts);

    /// <summary>
    /// Decides what Enter on a group does, as <see cref="Activate(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?)"/> would, and the
    /// inputs it needs: if anything below the group is stopping or has leftover processes, the decision is to kill those; otherwise
    /// it is to start the group's startable commands, in the group's plan. Nothing is stopped, started or killed here.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public PreparedActivation PrepareActivate(GroupEntry group)
    {
        lock (_sync)
        {
            EnsureRunMode();
        }

        return PlanActivate(group);
    }

    /// <summary><see cref="PrepareActivate(GroupEntry)"/> without the mode check, for the input queries, which work in both modes.</summary>
    private PreparedActivation PlanActivate(GroupEntry group)
    {
        EnsureOwned(group);
        List<CommandEntry> killable;
        List<PlanNode> children;
        lock (_sync)
        {
            killable = group.AllCommands.Where(IsKillable).ToList();
            children = killable.Count > 0 ? new List<PlanNode>() : PlanChildren(group, e => e.Process.CanStart && !UnderExclusive(e, group));
        }

        if (killable.Count > 0)
        {
            return new PreparedActivation(this, group, isGroup: true, Array.Empty<CommandEntry>(), killable, Array.Empty<CommandEntry>(), NoRequests);
        }

        List<CommandEntry> startable = CollectCommands(children);
        if (startable.Count == 0)
        {
            return new PreparedActivation(this, group, isGroup: true, Array.Empty<CommandEntry>(), Array.Empty<CommandEntry>(), startable, NoRequests);
        }

        bool refused;
        lock (_sync)
        {
            refused = GroupRefusal(group, children) is not null;
        }

        IReadOnlyList<InputRequest> requests = refused ? NoRequests : RequestsFor(startable);
        return new PreparedActivation(this, group, isGroup: true, Array.Empty<CommandEntry>(), Array.Empty<CommandEntry>(), startable, requests, refused);
    }

    /// <summary>
    /// Ctrl+C on command rows: cancels the innermost active run containing each target (that run fails, and so do the
    /// runs around it). Gracefully stops the targets that are running or stopping. Stop signals are sent in the background.
    /// A pending restart of any of the targets is revoked first: it completes with <see cref="OperationCanceledException"/>
    /// and starts nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public string? Stop(IReadOnlyList<CommandEntry> targets)
    {
        GroupOf(targets);
        RevokeRestarts(op => op.Commands.Overlaps(targets), force: false);
        CancelInnermostRuns(targets);

        List<CommandEntry> running;
        lock (_sync)
        {
            running = targets.Where(IsRunningOrStopping).ToList();
        }

        foreach (CommandEntry entry in running)
        {
            Task.Run(() => entry.Process.RequestStop());
        }

        return null;
    }

    /// <summary>
    /// Ctrl+C on a group: cancels every active run at or below the group, and the enclosing runs that have the group as
    /// a current or pending step (so they fail upward). Gracefully stops everything running below the group. A pending restart
    /// of any command below the group is revoked first: it completes with <see cref="OperationCanceledException"/> and starts nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public string? Stop(GroupEntry group)
    {
        EnsureOwned(group);
        RevokeRestarts(op => op.Commands.Overlaps(group.AllCommands), force: false);
        CancelRunsFor(group);

        List<CommandEntry> running;
        lock (_sync)
        {
            running = group.AllCommands.Where(IsRunningOrStopping).ToList();
        }

        foreach (CommandEntry entry in running)
        {
            Task.Run(() => entry.Process.RequestStop());
        }

        return null;
    }

    /// <summary>
    /// Force-kills the process trees of the targets. Never automatic. A pending restart of any of the targets is revoked first
    /// (it completes with <see cref="OperationCanceledException"/>) and starts nothing, not even after the kill.
    /// </summary>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public void ForceKill(IReadOnlyList<CommandEntry> targets)
    {
        GroupOf(targets);
        RevokeRestarts(op => op.Commands.Overlaps(targets), force: true);
        foreach (CommandEntry entry in targets)
        {
            entry.Process.ForceKill();
        }
    }

    /// <summary>
    /// The commands among <paramref name="commands"/> that a pending restart will start again (one that is still stopping
    /// them, or waiting for their runs to end), in the given order, with one handle per command. When several pending restarts
    /// wait for the same command, the first one found is used. Lets a second Ctrl+R ask instead of starting another restart.
    /// </summary>
    /// <exception cref="ArgumentException">A command does not belong to this session.</exception>
    public IReadOnlyList<PendingRestart> PendingRestartsOf(IReadOnlyList<CommandEntry> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        foreach (CommandEntry entry in commands)
        {
            EnsureOwned(entry);
        }

        var result = new List<PendingRestart>();
        lock (_sync)
        {
            foreach (CommandEntry entry in commands)
            {
                RestartOperation? op = _restarts.FirstOrDefault(o => !o.Cancelled && o.Commands.Contains(entry));
                if (op is not null)
                {
                    result.Add(new PendingRestart(entry, op, entry.Process.RunId));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Force-kills the processes that the pending restarts in <paramref name="pending"/> wait for. Unlike
    /// <see cref="ForceKill(IReadOnlyList{CommandEntry})"/>, the restarts are kept: they start the commands again as soon as
    /// the killed leaders have exited, and leftovers that would block the start are killed too. Commands with nothing to kill
    /// are skipped.
    /// </summary>
    /// <remarks>
    /// A handle is stale when its restart has finished or been revoked, or its command has started a newer run since the handle
    /// was taken. Stale handles are skipped, so a replacement run that a restart has already started is never killed.
    /// </remarks>
    /// <exception cref="ArgumentException">A command does not belong to this session.</exception>
    public void ForceKillForPendingRestart(IReadOnlyList<PendingRestart> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        foreach (PendingRestart handle in pending)
        {
            ArgumentNullException.ThrowIfNull(handle);
            EnsureOwned(handle.Command);
        }

        var current = new List<PendingRestart>();
        lock (_sync)
        {
            foreach (PendingRestart handle in pending)
            {
                if (!handle.Operation.Cancelled && _restarts.Contains(handle.Operation))
                {
                    current.Add(handle);
                }
            }
        }

        foreach (PendingRestart handle in current)
        {
            handle.Command.Process.ForceKill(handle.RunId); // does nothing unless the run is still current and has something to kill
        }
    }

    /// <summary>
    /// Ctrl+R on command rows: cancels the innermost runs containing the targets (and waits for the runs around them to end),
    /// stops the running or stopping targets and waits for their leaders to exit, then starts the targets that can start.
    /// Same as <see cref="PrepareRestart(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>
    /// followed by <see cref="RunRestartAsync"/>.
    /// </summary>
    /// <param name="inputs">Values for the input placeholders of the started commands. Null means no values.</param>
    /// <param name="scripts">The environment script values the started commands see. Null means no values.</param>
    /// <returns>A message naming targets that could not start, or the reason a sequence did not start; otherwise null.</returns>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> was cancelled, or the restart was revoked by a Stop of these targets, a ForceKill, StopAll,
    /// ForceKillAll or Dispose, before it started anything. Nothing is started then. A revocation that arrives while the
    /// targets are being started stops what was started and throws too.
    /// </exception>
    public async Task<string?> RestartAsync(
        IReadOnlyList<CommandEntry> targets,
        IReadOnlyDictionary<string, string>? inputs = null,
        ScriptValues? scripts = null,
        CancellationToken ct = default)
    {
        return await RunRestartAsync(PrepareRestart(targets, inputs, scripts, ct));
    }

    /// <summary>
    /// First half of <see cref="RestartAsync(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>:
    /// registers a restart of the targets as pending, without stopping or starting anything. From then on, Stop, ForceKill,
    /// StopAll, ForceKillAll and Dispose revoke it until <see cref="RunRestartAsync"/> runs it. Does not raise events, wait
    /// or touch processes, so it is cheap enough to call on a UI thread. Returns a restart with nothing to do when the targets
    /// are empty; running that returns null.
    /// </summary>
    /// <param name="scripts">The environment script values the started commands see. Null means no values.</param>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was already cancelled.</exception>
    public PreparedRestart PrepareRestart(
        IReadOnlyList<CommandEntry> targets,
        IReadOnlyDictionary<string, string>? inputs = null,
        ScriptValues? scripts = null,
        CancellationToken ct = default)
    {
        lock (_sync)
        {
            EnsureRunMode();
        }

        GroupEntry? group = GroupOf(targets);
        if (group is null)
        {
            return new PreparedRestart(this, null, null, Array.Empty<SequenceRun>(), LaunchValues.Empty);
        }

        ct.ThrowIfCancellationRequested();
        LaunchValues values = FreezeLaunch(inputs, scripts);
        List<CommandEntry> targetList = targets.ToList();

        lock (_sync)
        {
            List<SequenceRun> affected = ActiveRuns().Where(run => targetList.Any(target => run.Contains(target))).ToList();
            RestartOperation op = RegisterRestartLocked(group, new HashSet<CommandEntry>(targetList), ct);
            return new PreparedRestart(this, op, targetList, affected, values);
        }
    }

    /// <summary>
    /// Ctrl+R on a group: cancels the runs at or below it and the enclosing runs that contain it, stops everything running below
    /// it and waits for the leaders to exit, then runs the group as Enter does (without the kill step). The restart covers the
    /// group's restart set as it is when it is called (see <see cref="RestartSet"/>): for an exclusive group, only its active child.
    /// Same as <see cref="PrepareRestart(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>
    /// followed by <see cref="RunRestartAsync"/>.
    /// </summary>
    /// <param name="inputs">Values for the input placeholders of the started commands. Null means no values.</param>
    /// <param name="scripts">The environment script values the started commands see. Null means no values.</param>
    /// <returns>Messages about refused or blocked starts, or null.</returns>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> was cancelled, or the restart was revoked by a Stop of a command below the group, a Stop of the
    /// group, a ForceKill, StopAll, ForceKillAll or Dispose, before it started anything. Nothing is started then. A revocation
    /// that arrives while the group is being started stops what was started and throws too.
    /// </exception>
    public async Task<string?> RestartAsync(
        GroupEntry group,
        IReadOnlyDictionary<string, string>? inputs = null,
        ScriptValues? scripts = null,
        CancellationToken ct = default)
    {
        return await RunRestartAsync(PrepareRestart(group, inputs, scripts, ct));
    }

    /// <summary>
    /// First half of <see cref="RestartAsync(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>: registers a
    /// restart of the group's restart set as it is now (see <see cref="RestartSet"/>), as pending, without stopping or starting anything. Revocation works
    /// as for <see cref="PrepareRestart(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>.
    /// </summary>
    /// <param name="scripts">The environment script values the started commands see. Null means no values.</param>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was already cancelled.</exception>
    public PreparedRestart PrepareRestart(
        GroupEntry group,
        IReadOnlyDictionary<string, string>? inputs = null,
        ScriptValues? scripts = null,
        CancellationToken ct = default)
    {
        lock (_sync)
        {
            EnsureRunMode();
        }

        EnsureOwned(group);
        ct.ThrowIfCancellationRequested();
        LaunchValues values = FreezeLaunch(inputs, scripts);

        lock (_sync)
        {
            RestartOperation op = RegisterRestartLocked(group, RestartSet(group), ct);
            return new PreparedRestart(this, op, null, Array.Empty<SequenceRun>(), values);
        }
    }

    /// <summary>
    /// Second half of a restart: runs a restart made by <see cref="PrepareRestart(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>
    /// or <see cref="PrepareRestart(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>. Stops what must stop,
    /// waits for it, and starts what can start, as <see cref="RestartAsync(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>
    /// does. Call it once per prepared restart, from any thread, and not on a thread that must not wait.
    /// </summary>
    /// <returns>Messages about refused or blocked starts, or null. Null for a prepared restart with nothing to do.</returns>
    /// <exception cref="InvalidOperationException">The session is in edit mode, or the prepared restart has already been run.</exception>
    /// <exception cref="ArgumentException">The prepared restart was made by another session.</exception>
    /// <exception cref="OperationCanceledException">
    /// The restart was revoked (Stop, ForceKill, StopAll, ForceKillAll or Dispose) or its caller's token was cancelled after it was
    /// prepared, before it started anything. Nothing is started then. A revocation that arrives while the restart starts
    /// things stops what was started and throws too.
    /// </exception>
    public async Task<string?> RunRestartAsync(PreparedRestart prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        lock (_sync)
        {
            EnsureRunMode();
        }

        if (!ReferenceEquals(prepared.Owner, this))
        {
            throw new ArgumentException("The prepared restart was made by another session.", nameof(prepared));
        }

        if (!prepared.Claim())
        {
            throw new InvalidOperationException("The prepared restart has already been run.");
        }

        RestartOperation? op = prepared.Operation;
        if (op is null)
        {
            return null;
        }

        try
        {
            // Nothing is stopped or started by a restart that was revoked while it waited.
            lock (_sync)
            {
                ThrowIfRevokedLocked(op);
            }

            return prepared.Targets is null
                ? await RunGroupRestartAsync(op, prepared.Values)
                : await RunCommandRestartAsync(op, prepared.Targets, prepared.Affected, prepared.Values);
        }
        finally
        {
            EndRestart(op);
        }
    }

    /// <summary>The body of a restart of commands, after it was registered. Ends the restart's registration only in the caller.</summary>
    private async Task<string?> RunCommandRestartAsync(
        RestartOperation op,
        IReadOnlyList<CommandEntry> targets,
        IReadOnlyList<SequenceRun> affected,
        LaunchValues values)
    {
        CancelInnermostRuns(targets);
        await Task.WhenAll(affected.Select(run => run.Result)).WaitAsync(op.Token);

        List<CommandEntry> running;
        lock (_sync)
        {
            running = targets.Where(IsRunningOrStopping).ToList();
        }

        await StopAndAwaitExitAsync(running, op);

        var startable = new List<CommandEntry>();
        var blocked = new List<string>();
        lock (_sync)
        {
            ThrowIfRevokedLocked(op);
            foreach (CommandEntry entry in targets)
            {
                if (entry.Process.CanStart)
                {
                    startable.Add(entry);
                }
                else
                {
                    blocked.Add($"'{entry.Spec.Name}'");
                }
            }
        }

        var messages = new List<string>();
        var starts = new RestartLaunches();
        if (startable.Count > 0)
        {
            string? message = StartCommands(op.Group, startable, values, op, starts);
            if (message is not null)
            {
                messages.Add(message);
            }
        }

        await AwaitFirstLaunchAsync(op, starts);

        if (blocked.Count > 0)
        {
            messages.Add($"Cannot start {string.Join(", ", blocked)}: leftover processes from an earlier run are still running.");
        }

        return messages.Count == 0 ? null : string.Join(" ", messages);
    }

    /// <summary>The body of a restart of a group, after it was registered.</summary>
    private async Task<string?> RunGroupRestartAsync(RestartOperation op, LaunchValues values)
    {
        GroupEntry group = op.Group;
        List<SequenceRun> cancelled = CancelRunsFor(group);
        await Task.WhenAll(cancelled.Select(run => run.Result)).WaitAsync(op.Token);

        List<CommandEntry> running;
        lock (_sync)
        {
            running = group.AllCommands.Where(entry => op.Commands.Contains(entry) && IsRunningOrStopping(entry)).ToList();
        }

        await StopAndAwaitExitAsync(running, op);

        // Leftovers are checked before starting: a command started below is not a blocked one.
        List<string> blocked;
        lock (_sync)
        {
            ThrowIfRevokedLocked(op);
            blocked = group.AllCommands
                .Where(entry => op.Commands.Contains(entry) && !entry.Process.CanStart)
                .Select(entry => $"'{entry.Spec.Name}'")
                .ToList();
        }

        var messages = new List<string>();
        var starts = new RestartLaunches();
        string? message = StartGroup(group, values, op, starts);
        if (message is not null)
        {
            messages.Add(message);
        }

        await AwaitFirstLaunchAsync(op, starts);

        if (blocked.Count > 0)
        {
            messages.Add($"Cannot start {string.Join(", ", blocked)}: leftover processes from an earlier run are still running.");
        }

        return messages.Count == 0 ? null : string.Join(" ", messages);
    }

    /// <summary>
    /// The inputs that <see cref="Activate(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?)"/> would need for
    /// these targets: none when it would only kill, or would start nothing. Empty when no input is needed.
    /// </summary>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public IReadOnlyList<InputRequest> InputsForActivate(IReadOnlyList<CommandEntry> targets) =>
        PlanActivate(targets).Requests;

    /// <summary>
    /// The inputs that <see cref="Activate(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?)"/> would need for this group: none
    /// when it would only kill, or would be refused. Empty when no input is needed.
    /// </summary>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public IReadOnlyList<InputRequest> InputsForActivate(GroupEntry group) =>
        PlanActivate(group).Requests;

    /// <summary>
    /// True when the command could start by itself, but a start would be refused because of something else that is active: a
    /// running command of a sequential group above it, or an exclusive group above it that has another item active. False when
    /// the command cannot start now, is busy itself (queued or part of a running sequence), or nothing else holds it back. Only
    /// reads the state: nothing is started, stopped or killed, and it works in both modes.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
    /// <exception cref="ArgumentException">The command does not belong to this session.</exception>
    public bool IsStartBlocked(CommandEntry entry)
    {
        EnsureOwned(entry);
        lock (_sync)
        {
            return entry.Process.CanStart && !IsBusyCommand(entry) && CommandsRefusal(entry.Group, new[] { entry }) is not null;
        }
    }

    /// <summary>
    /// True when a start of the group is refused because of something outside it: the group is a sequential group that a run
    /// of another group has reserved, a group above it has a running command in a sequential group, or an exclusive group above it has
    /// another item active. What runs inside the group itself does not count, and an exclusive group is not blocked just because it cannot
    /// run as a whole. Only reads the state, in both modes.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="group"/> is null.</exception>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public bool IsStartBlocked(GroupEntry group)
    {
        EnsureOwned(group);
        lock (_sync)
        {
            return IsReservedSequentialGroup(group)
                || (group.Parent is { } parent && RunningRefusalAbove(parent, target: null) is not null)
                || ExclusiveRefusalAbove(group, target: null, view: null) is not null;
        }
    }

    /// <summary>
    /// The inputs that <see cref="RestartAsync(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>
    /// would need for these targets. Restart stops the running targets first, so targets that are running or stopping are
    /// included as if they would start; whether they do depends on their exit. Empty when the restart's start would be refused,
    /// allowing for the runs the restart cancels and the commands it stops. Empty when no input is needed.
    /// </summary>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public IReadOnlyList<InputRequest> InputsForRestart(IReadOnlyList<CommandEntry> targets) =>
        RequestsFor(RestartStartsOf(targets));

    /// <summary>
    /// The inputs that <see cref="RestartAsync(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/> would need for
    /// this group. Running and stopping commands below it are included as in <see cref="InputsForRestart(IReadOnlyList{CommandEntry})"/>.
    /// Empty when the restart's start would be refused, allowing for the runs the restart cancels and the commands it stops.
    /// </summary>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public IReadOnlyList<InputRequest> InputsForRestart(GroupEntry group) =>
        RequestsFor(RestartStartsOf(group));

    /// <summary>
    /// The commands that <see cref="RestartAsync(IReadOnlyList{CommandEntry}, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/>
    /// would start for these targets, in the given order: those that can start now, and those running or stopping, which it stops first
    /// (see <see cref="InputsForRestart(IReadOnlyList{CommandEntry})"/>). Empty when the restart's start would be refused, or when the
    /// targets are empty. Nothing is stopped or started here.
    /// </summary>
    /// <exception cref="ArgumentException">The targets are not all in the same group, or are not distinct commands in file order.</exception>
    public IReadOnlyList<CommandEntry> RestartStarts(IReadOnlyList<CommandEntry> targets) => RestartStartsOf(targets);

    /// <summary>
    /// The commands that <see cref="RestartAsync(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?, CancellationToken)"/> would
    /// start for this group: the commands below it that can start now, and those running or stopping, as for
    /// <see cref="RestartStarts(IReadOnlyList{CommandEntry})"/>. Empty when the restart's start would be refused.
    /// </summary>
    /// <exception cref="ArgumentException">The group does not belong to this session.</exception>
    public IReadOnlyList<CommandEntry> RestartStarts(GroupEntry group) => RestartStartsOf(group);

    /// <summary>
    /// The commands a restart of these targets starts, as <see cref="RestartStarts(IReadOnlyList{CommandEntry})"/> reports them: those
    /// that can start, or are running or stopping, when the start would not be refused. Empty for targets outside a group, or when refused.
    /// </summary>
    private IReadOnlyList<CommandEntry> RestartStartsOf(IReadOnlyList<CommandEntry> targets)
    {
        GroupEntry? group = GroupOf(targets);
        if (group is null)
        {
            return Array.Empty<CommandEntry>();
        }

        List<CommandEntry> willStart = targets.Where(WillStartAfterStop).ToList();
        if (willStart.Count == 0)
        {
            return Array.Empty<CommandEntry>();
        }

        bool refused;
        lock (_sync)
        {
            List<SequenceRun> affected = ActiveRuns().Where(run => targets.Any(target => run.Contains(target))).ToList();
            var view = new RestartView(
                affected,
                new HashSet<CommandEntry>(targets.Where(IsRunningOrStopping)));
            refused = CommandsRefusal(group, willStart, view) is not null;
        }

        return refused ? Array.Empty<CommandEntry>() : willStart;
    }

    /// <summary>
    /// The commands a restart of <paramref name="group"/> starts, as <see cref="RestartStarts(GroupEntry)"/> reports them: the commands of
    /// <see cref="RestartSet"/> that would start after a stop. Empty when the restart's start would be refused, allowing for the runs the
    /// restart cancels and the commands it stops.
    /// </summary>
    private IReadOnlyList<CommandEntry> RestartStartsOf(GroupEntry group)
    {
        EnsureOwned(group);
        List<PlanNode> children;
        bool refused = false;
        lock (_sync)
        {
            HashSet<CommandEntry> restarted = RestartSet(group);
            children = PlanChildren(group, e => WillStartAfterStop(e) && restarted.Contains(e));
            if (children.Count > 0)
            {
                var view = new RestartView(
                    RunsCancelledFor(group),
                    new HashSet<CommandEntry>(group.AllCommands.Where(IsRunningOrStopping)));
                refused = GroupRefusal(group, children, view) is not null;
            }
        }

        return refused ? Array.Empty<CommandEntry>() : CollectCommands(children);
    }

    /// <summary>Toggles the log file of a command. Does not change the spec or the dirty flag.</summary>
    /// <exception cref="InvalidOperationException">The session is in edit mode.</exception>
    /// <exception cref="ArgumentException">The command does not belong to this session.</exception>
    public void ToggleLog(CommandEntry entry)
    {
        string? logPath = null;
        lock (_sync)
        {
            EnsureRunMode("The log can only be turned on or off in run mode.");
            EnsureOwned(entry);
            if (!entry.Process.Output.IsLogging)
            {
                logPath = ResolveLogPath(entry);
            }
        }

        if (logPath is null)
        {
            entry.Process.Output.DisableLog();
        }
        else
        {
            entry.Process.Output.EnableLog(logPath);
        }

        RaiseEntryChanged(entry);
    }

    /// <summary>All commands that are running, stopping, or have leftover processes.</summary>
    public IReadOnlyList<CommandEntry> ActiveEntries
    {
        get
        {
            lock (_sync)
            {
                return AllEntries.Where(e => e.IsActive).ToList();
            }
        }
    }

    /// <summary>
    /// Quit: revokes all pending restarts (they complete with <see cref="OperationCanceledException"/> and start nothing), cancels
    /// all runs and gracefully stops all running commands (in the background).
    /// </summary>
    public void StopAll()
    {
        RevokeRestarts(_ => true, force: false);
        CancelAllRuns();
        List<CommandEntry> running;
        lock (_sync)
        {
            running = AllEntries.Where(IsRunningOrStopping).ToList();
        }

        foreach (CommandEntry entry in running)
        {
            Task.Run(() => entry.Process.RequestStop());
        }
    }

    /// <summary>
    /// Quit: revokes all pending restarts (they complete with <see cref="OperationCanceledException"/> and start nothing), cancels
    /// all runs and force-kills all active commands.
    /// </summary>
    public void ForceKillAll()
    {
        RevokeRestarts(_ => true, force: true);
        CancelAllRuns(force: true);
        foreach (CommandEntry entry in ActiveEntries)
        {
            entry.Process.ForceKill();
        }
    }

    /// <summary>Completes when the leaders of all commands, as they are now, have exited. Does not wait for later starts.</summary>
    public Task WaitForAllLeadersAsync(CancellationToken ct)
    {
        return Task.WhenAll(AllEntries.Select(e => e.Process.WaitForExitAsync(ct)));
    }

    /// <summary>
    /// Starts one command: checks that the input values the arguments and env values need are usable, and that the environment
    /// scripts it needs have values in <paramref name="values"/>, enables its log file if configured, then launches it with the launch
    /// spec of its ancestors and the script values, which expands the placeholders at launch. Returns false, with a system line in the
    /// output, if the launch could not be prepared, including when an input has no usable value or a script has not run. Nothing
    /// is launched or logged in that case.
    /// </summary>
    internal bool StartEntry(CommandEntry entry, LaunchValues values)
    {
        try
        {
            // The tree is read under the lock; the log file and the process are touched after it is released.
            LaunchSpec launch;
            string? logPath = null;
            lock (_sync)
            {
                CommandSpec spec = entry.Spec;
                IReadOnlyList<GroupSpec> groups = entry.Group.SpecChain();
                IReadOnlyDictionary<string, string> inputs = values.Inputs;
                foreach (ScriptOwner owner in OwnersOf(new[] { entry }))
                {
                    if (!values.Scripts.TryGet(owner.Reference, out _))
                    {
                        throw new InvalidOperationException($"env script of {owner.Label} has not run");
                    }
                }

                (IReadOnlyList<EnvLevel> fileLevels, IReadOnlyList<IReadOnlyDictionary<string, string?>?> groupValues) =
                    EnvironmentFor(entry.Source, entry.Group, values.Scripts);
                Placeholders.CheckInputs(LaunchTexts(fileLevels, groups, spec, OwnerArgs(entry)), inputs);
                launch = CommandLaunch.From(groups, spec, entry.Source.Dir, fileLevels, groupValues) with { Inputs = inputs };

                if (spec.Log.Enabled)
                {
                    logPath = ResolveLogPath(entry);
                }
            }

            if (logPath is not null)
            {
                entry.Process.Output.EnableLog(logPath);
            }

            entry.Process.Start(launch);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            entry.Process.Output.WriteSystem($"failed to start: {ex.Message}");
            return false;
        }
    }

    private string ResolveLogPath(CommandEntry entry) =>
        ConfigPaths.ResolveLogPath(entry.Group.SpecChain(), entry.Spec, entry.Source.LogsDir);

    /// <summary>
    /// Starts the given commands of a group: in sequence for a sequential group, otherwise each at once. Refuses, with a
    /// message, when the group already has a sequence, a command is part of a running sequence, or a command of a sequential
    /// group at or above it is still running (see <see cref="CommandsRefusal"/>). With a restart operation,
    /// the restart is checked for revocation before each launch: when it fails, what this batch started is stopped again and
    /// <see cref="OperationCanceledException"/> is thrown. A run started for the restart is recorded in <paramref name="starts"/>.
    /// </summary>
    private string? StartCommands(
        GroupEntry group,
        IReadOnlyList<CommandEntry> startable,
        LaunchValues values,
        RestartOperation? op = null,
        RestartLaunches? starts = null)
    {
        if (group.Mode == GroupMode.Sequential)
        {
            return StartSequence(group, startable, values, op, starts);
        }

        lock (_sync)
        {
            ThrowIfRevokedLocked(op);
            string? refusal = CommandsRefusal(group, startable);
            if (refusal is not null)
            {
                return refusal;
            }
        }

        var started = new List<CommandEntry>();
        bool abandoned = false;
        foreach (CommandEntry entry in startable)
        {
            if (IsRevoked(op))
            {
                abandoned = true;
                break; // FinishRestartStarts stops what was started and throws
            }

            if (StartEntry(entry, values))
            {
                started.Add(entry);
            }
        }

        if (op is not null)
        {
            FinishRestartStarts(op, started, Array.Empty<SequenceRun>(), abandoned);
        }

        return null;
    }

    /// <summary>
    /// Creates a sequence over the commands and starts it in the background. Returns a message if one cannot start. With a restart
    /// operation, the restart is taken out of the pending set, and the run is handed over to it (see <see cref="HandOver"/>).
    /// </summary>
    private string? StartSequence(
        GroupEntry group,
        IReadOnlyList<CommandEntry> entries,
        LaunchValues values,
        RestartOperation? op,
        RestartLaunches? starts)
    {
        var run = new SequenceRun(this, group, entries.Select(e => new PlanNode(e)).ToList(), values);

        lock (_sync)
        {
            ThrowIfRevokedLocked(op);
            string? refusal = CommandsRefusal(group, entries);
            if (refusal is not null)
            {
                return refusal;
            }

            Register(run);
            UnregisterRestartLocked(op);
        }

        HandOver(run, op, starts);
        return null;
    }

    /// <summary>
    /// Starts a registered run. With a restart operation, the caller's token cancels the run until its first command launches
    /// (see <see cref="SequenceRun.WatchRestartUntilLaunch"/>), and the restart is given the run to wait for. The run is started
    /// outside the lock.
    /// </summary>
    private void HandOver(SequenceRun run, RestartOperation? op, RestartLaunches? starts)
    {
        if (op is not null)
        {
            run.WatchRestartUntilLaunch(op.Token);
            starts?.Runs.Add(run);
        }

        Launch(run);
    }

    /// <summary>
    /// Runs a group (see <see cref="Activate(GroupEntry, IReadOnlyDictionary{string, string}?, ScriptValues?)"/>) without the kill step. Returns a message when
    /// it is refused. With a restart operation, the restart's revocation is checked before the plan starts, and what it started is recorded in
    /// <paramref name="starts"/>. With <paramref name="only"/>, just those commands may start. Without a restart operation (Enter), the
    /// commands under an exclusive group are left out; a restart's commands are already those of its restart set.
    /// </summary>
    private string? StartGroup(
        GroupEntry group,
        LaunchValues values,
        RestartOperation? op = null,
        RestartLaunches? starts = null,
        IReadOnlySet<CommandEntry>? only = null)
    {
        SequenceRun? run = null;
        List<PlanNode> children;
        lock (_sync)
        {
            ThrowIfRevokedLocked(op);
            // Enter (no operation) leaves out what is under an exclusive group; a restart's commands are already restricted by op.
            children = PlanChildren(
                group,
                e => e.Process.CanStart
                    && (op is null || op.Commands.Contains(e))
                    && (op is not null || !UnderExclusive(e, group))
                    && (only is null || only.Contains(e)));
            if (children.Count == 0)
            {
                return null;
            }

            string? refusal = GroupRefusal(group, children);
            if (refusal is not null)
            {
                return refusal;
            }

            if (group.Mode == GroupMode.Sequential)
            {
                run = new SequenceRun(this, group, children, values);
                Register(run);
                UnregisterRestartLocked(op);
            }
        }

        if (run is not null)
        {
            HandOver(run, op, starts);
            return null;
        }

        // Untracked: the branches run on their own. A restart waits only for the first launch of the runs it created.
        var createdRuns = new List<SequenceRun>();
        StartBranches(children, owner: null, values, createdRuns, op);
        if (op is not null)
        {
            var planned = new List<CommandEntry>();
            foreach (PlanNode child in children)
            {
                child.CollectCommands(planned);
            }

            starts?.Commands.AddRange(planned);
            starts?.Runs.AddRange(createdRuns);
            FinishRestartStarts(op, planned, createdRuns);
        }

        return null;
    }

    /// <summary>
    /// The plan of a group's startable items: commands that <paramref name="startable"/> accepts, and sub-groups that still have
    /// something to start. Caller holds <c>_sync</c>.
    /// </summary>
    private static List<PlanNode> PlanChildren(GroupEntry group, Func<CommandEntry, bool> startable)
    {
        var nodes = new List<PlanNode>();
        foreach (ItemEntry item in group.Items)
        {
            if (item is CommandEntry command)
            {
                if (startable(command))
                {
                    nodes.Add(new PlanNode(command));
                }
            }
            else if (item is GroupEntry child)
            {
                List<PlanNode> children = PlanChildren(child, startable);
                if (children.Count > 0)
                {
                    nodes.Add(new PlanNode(child, children));
                }
            }
        }

        return nodes;
    }

    /// <summary>
    /// The reason a plan cannot start: a sequential group in it already has a run, a sequential group in it has a command that
    /// is still running or stopping, or a command in it is busy. Null when it can. With a <paramref name="view"/>, the runs it
    /// ends and the commands it stops are not counted (see <see cref="CommandsRefusal"/>). Caller holds <c>_sync</c>.
    /// </summary>
    private string? RefusalFor(IReadOnlyList<PlanNode> nodes, RestartView? view = null)
    {
        foreach (PlanNode node in nodes)
        {
            if (node.Command is { } command)
            {
                if (IsBusyCommand(command, view))
                {
                    return BusyMessage(command);
                }
            }
            else if (node.Group is { } group)
            {
                if (group.Mode == GroupMode.Sequential && ActiveSequenceOf(group, view) is not null)
                {
                    return $"A sequence is already running in group '{group.Name}'.";
                }

                if (RunningRefusalIn(group, target: null, view) is { } running)
                {
                    return running;
                }

                if (IsReservedSequentialGroup(group, view))
                {
                    return $"Group '{group.Name}' is already part of a running sequence.";
                }

                string? nested = RefusalFor(node.Children, view);
                if (nested is not null)
                {
                    return nested;
                }

                if (ExclusiveRefusalIn(group, ItemsOf(node.Children), target: null, view) is { } exclusive)
                {
                    return exclusive;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The reason <see cref="StartCommands"/> would refuse these commands, or null: a sequential group already has a run, a
    /// command is part of a running sequence, or a command of a sequential group at or above the group is still running or
    /// stopping, or an exclusive group at or above the group has another item active or would start more than one of its items
    /// (see <see cref="ExclusiveRefusalIn"/> and <see cref="ExclusiveRefusalAbove"/>). With a <paramref name="view"/> (a restart's
    /// prediction), the runs it ends do not count, a queued command only counts when no run it ends contains it, and a command it
    /// stops does not block. Caller holds <c>_sync</c>.
    /// </summary>
    private string? CommandsRefusal(GroupEntry group, IReadOnlyList<CommandEntry> startable, RestartView? view = null)
    {
        if (group.Mode == GroupMode.Sequential && ActiveSequenceOf(group, view) is not null)
        {
            return $"A sequence is already running in group '{group.Name}'.";
        }

        CommandEntry? busy = startable.FirstOrDefault(entry => IsBusyCommand(entry, view));
        if (busy is not null)
        {
            return BusyMessage(busy);
        }

        if (startable.Count == 0)
        {
            return null;
        }

        string target = startable[0].Spec.Name;
        if (RunningRefusalAbove(group, target, view) is { } running)
        {
            return running;
        }

        return ExclusiveRefusalIn(group, startable, target, view) ?? ExclusiveRefusalAbove(group, target, view);
    }

    /// <summary>
    /// The reason <see cref="StartGroup"/> would refuse the plan of a group, or null: a sequential group already has a run, a
    /// group is part of a running sequence, a sequential group at or above the group has a command still running or stopping,
    /// or the plan is refused by <see cref="RefusalFor"/>, or an exclusive group at or above the group, or the group itself when it is
    /// exclusive, has another item active (see <see cref="ExclusiveRefusalIn"/>). With a <paramref name="view"/>, as for <see cref="CommandsRefusal"/>.
    /// Caller holds <c>_sync</c>.
    /// </summary>
    private string? GroupRefusal(GroupEntry group, IReadOnlyList<PlanNode> children, RestartView? view = null)
    {
        if (group.Mode == GroupMode.Sequential && ActiveSequenceOf(group, view) is not null)
        {
            return $"A sequence is already running in group '{group.Name}'.";
        }

        if (IsReservedSequentialGroup(group, view))
        {
            return $"Group '{group.Name}' is already part of a running sequence.";
        }

        if (RunningRefusalAbove(group, target: null, view) is { } running)
        {
            return running;
        }

        if (RefusalFor(children, view) is { } planned)
        {
            return planned;
        }

        return ExclusiveRefusalIn(group, ItemsOf(children), target: null, view) ?? ExclusiveRefusalAbove(group, target: null, view);
    }

    /// <summary>
    /// The reason a start in <paramref name="group"/> is refused because a sequential group at or above it has a command that is
    /// running or stopping, or null. Sequential groups run one command at a time, so a command that a cancelled run left running
    /// blocks new starts in its group until it has exited. <paramref name="target"/> names the command being started; null for a group.
    /// <paramref name="view"/> is passed on to <see cref="RunningRefusalIn"/>. Caller holds <c>_sync</c>.
    /// </summary>
    private static string? RunningRefusalAbove(GroupEntry group, string? target, RestartView? view = null)
    {
        for (GroupEntry? ancestor = group; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (RunningRefusalIn(ancestor, target, view) is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }

    /// <summary>
    /// The reason a new run of <paramref name="group"/> would be refused because one of its commands is running or stopping, or
    /// null. Commands in its sub-groups count too: they are steps of the group's run. Null for a parallel group. Only the group's
    /// own subtree is looked at, not its ancestors, so that a run's steps that are starting together do not block each other.
    /// With a <paramref name="view"/>, commands it stops do not count. Caller holds <c>_sync</c>.
    /// </summary>
    private static string? RunningRefusalIn(GroupEntry group, string? target, RestartView? view = null)
    {
        if (group.Mode != GroupMode.Sequential)
        {
            return null;
        }

        CommandEntry? running = group.AllCommands.FirstOrDefault(
            entry => IsRunningOrStopping(entry) && (view is null || !view.Stopped.Contains(entry)));
        if (running is null)
        {
            return null;
        }

        string blocker = $"'{running.Spec.Name}' in sequential group '{group.Name}' is still running.";
        return target is null ? $"Cannot start: {blocker}" : $"Cannot start '{target}': {blocker}";
    }

    /// <summary>
    /// The reason a start of <paramref name="branches"/> (items of <paramref name="group"/>) is refused by the group's exclusive mode, or null.
    /// Only an exclusive group is checked. Starting more than one of its items at once is refused. Starting one is refused while another of
    /// its items is active: a command of it is running or stopping, or busy (see <see cref="ActiveIn"/>). A running command is named before
    /// a busy one. <paramref name="target"/> names the command being started; null for a group. <paramref name="view"/> is passed on as for
    /// <see cref="RunningRefusalIn"/>, and busy commands are judged with it too. Caller holds <c>_sync</c>.
    /// </summary>
    private string? ExclusiveRefusalIn(GroupEntry group, IReadOnlyCollection<ItemEntry> branches, string? target, RestartView? view)
    {
        if (group.Mode != GroupMode.Exclusive || branches.Count == 0)
        {
            return null;
        }

        if (branches.Count > 1)
        {
            return $"Only one item of exclusive group '{group.Name}' can run at a time.";
        }

        ItemEntry branch = branches.Single();
        List<ItemEntry> others = group.Items.Where(item => !ReferenceEquals(item, branch)).ToList();
        string prefix = target is null ? "Cannot start: " : $"Cannot start '{target}': ";

        foreach (ItemEntry other in others)
        {
            if (RunningIn(other, view) is { } running)
            {
                return $"{prefix}'{running.Spec.Name}' in exclusive group '{group.Name}' is still running.";
            }
        }

        foreach (ItemEntry other in others)
        {
            if (BusyIn(other, view) is { } busy)
            {
                return $"{prefix}'{busy.Spec.Name}' in exclusive group '{group.Name}' is part of a running sequence.";
            }
        }

        return null;
    }

    /// <summary>
    /// The reason a start of <paramref name="group"/> is refused by an exclusive group at or above it, or null. On the path up, the
    /// child of each exclusive ancestor is the item that starts, and no other child of it may be active (see <see cref="ExclusiveRefusalIn"/>).
    /// Caller holds <c>_sync</c>.
    /// </summary>
    private string? ExclusiveRefusalAbove(GroupEntry group, string? target, RestartView? view)
    {
        ItemEntry child = group;
        for (GroupEntry? ancestor = group.Parent; ancestor is not null; child = ancestor, ancestor = ancestor.Parent)
        {
            if (ExclusiveRefusalIn(ancestor, new[] { child }, target, view) is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }

    /// <summary>The items that plan nodes start, in order: each node's command, or its group.</summary>
    private static IReadOnlyCollection<ItemEntry> ItemsOf(IEnumerable<PlanNode> nodes) =>
        nodes.Select(node => (ItemEntry?)node.Command ?? node.Group!).ToList();

    /// <summary>The command itself, or every command below a group.</summary>
    private static IEnumerable<CommandEntry> CommandsOf(ItemEntry item) =>
        item is CommandEntry command ? new[] { command } : ((GroupEntry)item).AllCommands;

    /// <summary>The first command of the item that is running or stopping, except those <paramref name="view"/> stops; null when none.</summary>
    private static CommandEntry? RunningIn(ItemEntry item, RestartView? view) =>
        CommandsOf(item).FirstOrDefault(entry => IsRunningOrStopping(entry) && (view is null || !view.Stopped.Contains(entry)));

    /// <summary>The first command of the item that is busy (see <see cref="IsBusyCommand"/>); null when none. Caller holds <c>_sync</c>.</summary>
    private CommandEntry? BusyIn(ItemEntry item, RestartView? view) =>
        CommandsOf(item).FirstOrDefault(entry => IsBusyCommand(entry, view));

    /// <summary>
    /// True when an item of an exclusive group is active: a command of it is running or stopping, or busy. A command that exited with
    /// leftover processes is not active. Caller holds <c>_sync</c>.
    /// </summary>
    private bool ActiveIn(ItemEntry item, RestartView? view) => RunningIn(item, view) is not null || BusyIn(item, view) is not null;

    /// <summary>
    /// True when an exclusive group is on the path from the command's group up to and including <paramref name="root"/>. Enter on the root
    /// leaves such a command out: an exclusive group cannot run as a whole. Caller holds <c>_sync</c>.
    /// </summary>
    private static bool UnderExclusive(CommandEntry entry, GroupEntry root)
    {
        for (GroupEntry? group = entry.Group; group is not null; group = group.Parent)
        {
            if (group.Mode == GroupMode.Exclusive)
            {
                return true;
            }

            if (ReferenceEquals(group, root))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// The commands a restart of <paramref name="group"/> stops and starts. For an exclusive group, only its active child, the first item in
    /// file order that is active: none when no child is, a command as itself, a group as its own restart set. Otherwise every direct
    /// command, and the restart set of every sub-group. Caller holds <c>_sync</c>.
    /// </summary>
    private HashSet<CommandEntry> RestartSet(GroupEntry group)
    {
        var commands = new HashSet<CommandEntry>();
        AddRestartSet(group, commands);
        return commands;
    }

    /// <summary><see cref="RestartSet(GroupEntry)"/>, added to <paramref name="into"/>. Caller holds <c>_sync</c>.</summary>
    private void AddRestartSet(GroupEntry group, HashSet<CommandEntry> into)
    {
        if (group.Mode == GroupMode.Exclusive)
        {
            switch (group.Items.FirstOrDefault(item => ActiveIn(item, view: null)))
            {
                case CommandEntry command:
                    into.Add(command);
                    break;
                case GroupEntry active:
                    AddRestartSet(active, into);
                    break;
            }

            return;
        }

        into.UnionWith(group.Commands);
        foreach (GroupEntry sub in group.Groups)
        {
            AddRestartSet(sub, into);
        }
    }

    /// <summary>
    /// Registers a sub-run on its group and starts it. Returns the reason it cannot start, or null when it did: the group has an
    /// active run, or a command below it is running or stopping (see <see cref="RunningRefusalIn"/>). With a restart operation, the
    /// caller's token cancels the run until its first command launches (see <see cref="HandOver"/>).
    /// </summary>
    internal string? TryStart(SequenceRun run, RestartOperation? op = null)
    {
        lock (_sync)
        {
            if (run.Group.ActiveSequence is not null)
            {
                return $"A sequence is already running in group '{run.Group.Name}'.";
            }

            if (RunningRefusalIn(run.Group, target: null) is { } running)
            {
                return running;
            }

            Register(run);
        }

        if (op is not null)
        {
            run.WatchRestartUntilLaunch(op.Token);
        }

        Launch(run);
        return null;
    }

    /// <summary>Makes the run the active run of its group and marks its planned commands queued. Caller holds <c>_sync</c>.</summary>
    private static void Register(SequenceRun run)
    {
        run.Group.ActiveSequence = run;
        foreach (CommandEntry entry in run.PlannedCommands)
        {
            entry.IsQueued = true;
        }
    }

    /// <summary>
    /// Starts a registered run in the background. Events are raised outside the lock. Every caller that registers a run calls
    /// this, and it starts the run even if a handler throws while the planned commands are announced, so a registered run is
    /// never left without a task. The run's <see cref="SequenceRun.Result"/> settles only after <see cref="RunAsync"/> has
    /// returned, that is after the run has been removed from its group.
    /// </summary>
    private void Launch(SequenceRun run)
    {
        try
        {
            foreach (CommandEntry entry in run.PlannedCommands)
            {
                RaiseEntryChanged(entry);
            }
        }
        finally
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    run.SettleResult(await run.RunAsync().ConfigureAwait(false));
                }
                catch (Exception ex)
                {
                    run.FailResult(ex);
                }
            });
        }
    }

    /// <summary>
    /// Starts the branches of a parallel group's planned children now: a command is started, a sequential group becomes a
    /// run, and a parallel group recurses. Each branch completes with true on success. With an <paramref name="owner"/>
    /// run, a branch started after the owner was cancelled is stopped as the owner would stop it. With a restart operation
    /// <paramref name="op"/>, no further branch is started once it is revoked or its caller cancelled it.
    /// </summary>
    internal List<Task<bool>> StartBranches(
        IReadOnlyList<PlanNode> children,
        SequenceRun? owner,
        LaunchValues values,
        List<SequenceRun>? createdRuns = null,
        RestartOperation? op = null)
    {
        var branches = new List<Task<bool>>();
        foreach (PlanNode child in children)
        {
            if (IsRevoked(op))
            {
                Unqueue(child); // not started: the restart that planned it was revoked
                continue;
            }

            if (child.Command is { } command)
            {
                branches.Add(StartBranchCommand(command, owner, values));
            }
            else if (child.Group is { } group)
            {
                if (group.Mode == GroupMode.Sequential)
                {
                    var run = new SequenceRun(this, group, child.Children, values, owner);
                    string? refusal = TryStart(run, op);
                    if (refusal is null)
                    {
                        createdRuns?.Add(run);
                        // A branch started under a cancelled owner gets the owner's aim: it may already be starting a command.
                        if (owner is not null && owner.TryGetCancelAim(out IReadOnlyCollection<CommandEntry>? ownerAim))
                        {
                            run.Cancel(owner.IsForced, ownerAim);
                        }

                        branches.Add(run.Result);
                    }
                    else
                    {
                        Unqueue(child);
                        WriteRefusal(child, refusal);
                        branches.Add(Task.FromResult(false));
                    }
                }
                else
                {
                    branches.Add(AllSucceedAsync(StartBranches(child.Children, owner, values, createdRuns, op)));
                }
            }
        }

        return branches;
    }

    /// <summary>
    /// Starts a branch command and completes when its leader exits: true when <see cref="Succeeded"/>. A branch outside any
    /// run (<paramref name="owner"/> is null) writes no "sequence cancelled" line.
    /// </summary>
    private Task<bool> StartBranchCommand(CommandEntry entry, SequenceRun? owner, LaunchValues values)
    {
        entry.IsQueued = false;
        if (owner is { IsCancelled: true })
        {
            return Task.FromResult(false);
        }

        if (!entry.Process.CanStart)
        {
            if (owner is not null)
            {
                entry.Process.Output.WriteSystem("sequence cancelled: command cannot start");
            }

            return Task.FromResult(false);
        }

        if (owner is not null && !owner.TryBeginLaunch())
        {
            return Task.FromResult(false);
        }

        if (!StartEntry(entry, values) || entry.Process.Snapshot.State == ProcessState.FailedToStart)
        {
            return Task.FromResult(false);
        }

        owner?.StopIfCancelled(entry);
        return WaitBranchAsync(entry, owner is not null);
    }

    private static async Task<bool> WaitBranchAsync(CommandEntry entry, bool inRun)
    {
        await entry.Process.WaitForExitAsync().ConfigureAwait(false);

        ProcessSnapshot snapshot = entry.Process.Snapshot;
        if (Succeeded(snapshot))
        {
            return true;
        }

        if (inRun)
        {
            entry.Process.Output.WriteSystem(CancelledMessage(snapshot));
        }

        return false;
    }

    /// <summary>
    /// True when a finished run counts as a success: it was not stopped and its leader exited with code 0. A stopped run
    /// ends its sequence whatever its exit code, because such codes (130, 255, 0xC000013A, ...) are not verdicts.
    /// </summary>
    internal static bool Succeeded(ProcessSnapshot snapshot) => !snapshot.StopRequested && snapshot.ExitCode == 0;

    /// <summary>The "sequence cancelled" line for a run that did not <see cref="Succeeded"/>.</summary>
    internal static string CancelledMessage(ProcessSnapshot snapshot) => snapshot.StopRequested
        ? "sequence cancelled: stopped"
        : $"sequence cancelled: exit code {snapshot.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"}";

    /// <summary>Completes with true when every task succeeds, and with false as soon as one fails. Others are not cancelled.</summary>
    internal static async Task<bool> AllSucceedAsync(IReadOnlyList<Task<bool>> tasks, CancellationToken ct = default)
    {
        var remaining = tasks.ToList();
        while (remaining.Count > 0)
        {
            Task<bool> finished = await Task.WhenAny(remaining).WaitAsync(ct).ConfigureAwait(false);
            remaining.Remove(finished);
            if (!await finished.ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Clears the queued flags of the commands in a planned step that will not run.</summary>
    internal void Unqueue(PlanNode node)
    {
        var entries = new List<CommandEntry>();
        node.CollectCommands(entries);
        lock (_sync)
        {
            foreach (CommandEntry entry in entries)
            {
                entry.IsQueued = false;
            }
        }

        foreach (CommandEntry entry in entries)
        {
            RaiseEntryChanged(entry);
        }
    }

    /// <summary>Writes a reason into the output of the first command of a step that did not start.</summary>
    internal static void WriteRefusal(PlanNode node, string message)
    {
        var entries = new List<CommandEntry>();
        node.CollectCommands(entries);
        if (entries.Count > 0)
        {
            entries[0].Process.Output.WriteSystem(message);
        }
    }

    /// <summary>Called by a run when it ends: clears its group's active run and refreshes its commands.</summary>
    internal void FinishSequence(SequenceRun run)
    {
        lock (_sync)
        {
            if (ReferenceEquals(run.Group.ActiveSequence, run))
            {
                run.Group.ActiveSequence = null;
            }
        }

        foreach (CommandEntry entry in run.PlannedCommands)
        {
            RaiseEntryChanged(entry);
        }
    }

    /// <summary>Adds a restart to the pending set. Caller holds <c>_sync</c>.</summary>
    private RestartOperation RegisterRestartLocked(GroupEntry group, HashSet<CommandEntry> commands, CancellationToken ct)
    {
        var op = new RestartOperation(group, commands, ct);
        _restarts.Add(op);
        return op;
    }

    /// <summary>Takes a restart out of the pending set, so that no later revocation finds it. Caller holds <c>_sync</c>.</summary>
    private void UnregisterRestartLocked(RestartOperation? op)
    {
        if (op is not null)
        {
            _restarts.Remove(op);
        }
    }

    /// <summary>
    /// Ends a restart: takes it out of the pending set, and disposes its source unless a revocation still has to cancel it.
    /// Safe to call more than once.
    /// </summary>
    private void EndRestart(RestartOperation op)
    {
        bool dispose;
        lock (_sync)
        {
            _restarts.Remove(op);
            dispose = op.Finish();
        }

        if (dispose)
        {
            op.Dispose();
        }
    }

    /// <summary>
    /// Revokes the pending restarts that match, so that they start nothing. The matches are marked under <c>_sync</c>; the tokens
    /// are cancelled after it is released, since cancelling runs callbacks. Call before cancelling runs or stopping processes,
    /// so that a restart cannot start what they stop.
    /// </summary>
    private void RevokeRestarts(Func<RestartOperation, bool> matches, bool force)
    {
        var revoked = new List<RestartOperation>();
        lock (_sync)
        {
            foreach (RestartOperation op in _restarts)
            {
                if (matches(op))
                {
                    op.Revoke(force);
                    revoked.Add(op);
                }
            }
        }

        foreach (RestartOperation op in revoked)
        {
            op.CancelToken();
            bool dispose;
            lock (_sync)
            {
                dispose = op.EndCancel();
            }

            if (dispose)
            {
                op.Dispose();
            }
        }
    }

    /// <summary>
    /// Throws if the restart may not start anything: it was revoked, or its caller cancelled it. A null operation never throws.
    /// Caller holds <c>_sync</c>, and registers or starts in the same lock section, so that a revocation cannot intervene.
    /// </summary>
    private static void ThrowIfRevokedLocked(RestartOperation? op)
    {
        if (IsRevokedLocked(op))
        {
            throw new OperationCanceledException(op!.Token);
        }
    }

    /// <summary>True if the restart was revoked or its caller cancelled it. False for a null operation. Caller holds <c>_sync</c>.</summary>
    private static bool IsRevokedLocked(RestartOperation? op) =>
        op is not null && (op.Cancelled || op.Token.IsCancellationRequested);

    /// <summary>As <see cref="IsRevokedLocked"/>, taking the lock. False for a null operation.</summary>
    private bool IsRevoked(RestartOperation? op)
    {
        if (op is null)
        {
            return false;
        }

        lock (_sync)
        {
            return IsRevokedLocked(op);
        }
    }

    /// <summary>
    /// Sends the stop to each running command in the background, then waits for their leaders to exit. The stops are sent even
    /// if the restart is revoked meanwhile (a stop write can block on a full stdin pipe); only the waiting is cancellable.
    /// </summary>
    private static async Task StopAndAwaitExitAsync(IReadOnlyList<CommandEntry> running, RestartOperation op)
    {
        Task[] dispatches = running.Select(entry => Task.Run(() => entry.Process.RequestStop())).ToArray();
        // If the wait below is abandoned, a fault of a stop dispatch must still be observed rather than escape unobserved.
        Task dispatched = ObserveFaults(Task.WhenAll(dispatches));

        await dispatched.WaitAsync(op.Token);
        await Task.WhenAll(running.Select(entry => entry.Process.WaitForExitAsync(op.Token)));
    }

    /// <summary>
    /// Runs after a restart has started processes outside the lock. A revocation or the caller's cancellation may have missed what was
    /// started after its own pass, so the processes started here and the runs created here are stopped as the revoker would stop them
    /// (a graceful stop is sent in the background, since an input stop can block on a full stdin pipe), and the restart throws.
    /// Otherwise nothing happens, unless <paramref name="abandoned"/> is set: a batch that gave up before its last start is undone and
    /// throws in any case. A revocation that arrives after this check finds the processes already started and stops them itself.
    /// </summary>
    private void FinishRestartStarts(
        RestartOperation op,
        IReadOnlyList<CommandEntry> started,
        IReadOnlyList<SequenceRun> createdRuns,
        bool abandoned = false)
    {
        bool revoked;
        bool forced;
        lock (_sync)
        {
            revoked = IsRevokedLocked(op);
            forced = op.Forced;
        }

        if (!revoked && !abandoned)
        {
            return;
        }

        foreach (SequenceRun run in createdRuns)
        {
            run.Cancel(forced);
        }

        foreach (CommandEntry entry in started)
        {
            StopAsRevoked(entry, forced);
        }

        foreach (SequenceRun run in createdRuns)
        {
            foreach (CommandEntry entry in run.PlannedCommands)
            {
                StopAsRevoked(entry, forced);
            }
        }

        throw new OperationCanceledException(op.Token);
    }

    /// <summary>
    /// Waits until each run that a restart handed over has launched its first command, or has ended without one. A run that the
    /// restart's token cancelled before that launched nothing; then the restart undoes what it started and throws, as
    /// <see cref="FinishRestartStarts"/> does. Once a first command has launched, the token no longer reaches the run.
    /// </summary>
    private async Task AwaitFirstLaunchAsync(RestartOperation op, RestartLaunches starts)
    {
        if (starts.Runs.Count == 0)
        {
            return;
        }

        await Task.WhenAll(starts.Runs.Select(run => run.FirstLaunch));
        if (!starts.Runs.Any(run => run.CancelledByRestartToken))
        {
            return;
        }

        List<CommandEntry> planned = starts.Commands
            .Concat(starts.Runs.SelectMany(run => run.PlannedCommands))
            .Distinct()
            .ToList();
        FinishRestartStarts(op, planned, starts.Runs, abandoned: true);
    }

    /// <summary>What one restart started: the commands of its batch, and the runs it handed over.</summary>
    private sealed class RestartLaunches
    {
        public List<CommandEntry> Commands { get; } = new();

        public List<SequenceRun> Runs { get; } = new();
    }

    /// <summary>
    /// Stops a command started by a revoked restart, as a Stop (or a ForceKill when forced) would. Mirrors SequenceRun.StopIfCancelled,
    /// except that the graceful stop is sent in the background and not waited for.
    /// </summary>
    private static void StopAsRevoked(CommandEntry entry, bool forced)
    {
        if (forced)
        {
            entry.Process.ForceKill();
        }
        else if (entry.Process.Snapshot.State == ProcessState.Running)
        {
            ObserveFaults(Task.Run(() => entry.Process.RequestStop()));
        }
    }

    /// <summary>Makes sure a fault of a task nobody awaits is observed rather than escaping as an unobserved exception.</summary>
    private static Task ObserveFaults(Task task)
    {
        _ = task.ContinueWith(
            t => { _ = t.Exception; },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
        return task;
    }

    /// <summary>
    /// Every active run in the session, nested ones included, except those that <paramref name="view"/> ends. Caller holds <c>_sync</c>.
    /// </summary>
    private List<SequenceRun> ActiveRuns(RestartView? view = null) =>
        GroupEntry.Walk(_groups)
            .OfType<GroupEntry>()
            .Select(g => g.ActiveSequence)
            .OfType<SequenceRun>()
            .Where(run => view is null || !view.Ending.Contains(run))
            .ToList();

    /// <summary>The group's active run, unless <paramref name="view"/> ends it. Caller holds <c>_sync</c>.</summary>
    private static SequenceRun? ActiveSequenceOf(GroupEntry group, RestartView? view) =>
        group.ActiveSequence is { } run && (view is null || !view.Ending.Contains(run)) ? run : null;

    /// <summary>
    /// The innermost active run containing each target is cancelled. Innermost is the deepest group among the runs that
    /// contain the target; runs around it fail through their awaited steps. The runs are chosen under the lock and cancelled
    /// after it is released, since cancelling raises events. The cancellations are aimed at the targets: a command of those runs
    /// that is not a target, and is being started at the time, keeps running.
    /// </summary>
    private List<SequenceRun> CancelInnermostRuns(IReadOnlyList<CommandEntry> targets)
    {
        var innermost = new List<SequenceRun>();
        lock (_sync)
        {
            List<SequenceRun> runs = ActiveRuns();
            foreach (CommandEntry target in targets)
            {
                SequenceRun? run = runs
                    .Where(candidate => candidate.Contains(target))
                    .OrderByDescending(candidate => candidate.Group.Depth)
                    .FirstOrDefault();
                if (run is not null && !innermost.Contains(run))
                {
                    innermost.Add(run);
                }
            }
        }

        foreach (SequenceRun run in innermost)
        {
            run.Cancel(aimedAt: targets);
        }

        return innermost;
    }

    /// <summary>
    /// Cancels the runs at or below the group, and the enclosing runs that have the group as a step. Returns the runs cancelled.
    /// The runs are chosen under the lock and cancelled after it is released.
    /// </summary>
    private List<SequenceRun> CancelRunsFor(GroupEntry group)
    {
        List<SequenceRun> runs;
        lock (_sync)
        {
            runs = RunsCancelledFor(group);
        }

        foreach (SequenceRun run in runs)
        {
            run.Cancel();
        }

        return runs;
    }

    /// <summary>
    /// The runs that <see cref="CancelRunsFor"/> cancels for the group: the active runs at or below it, and the enclosing runs that
    /// have it as a step. Caller holds <c>_sync</c>.
    /// </summary>
    private static List<SequenceRun> RunsCancelledFor(GroupEntry group)
    {
        var runs = new List<SequenceRun>();
        foreach (GroupEntry inside in group.SelfAndDescendantGroups())
        {
            if (inside.ActiveSequence is { } insideRun)
            {
                runs.Add(insideRun);
            }
        }

        for (GroupEntry? ancestor = group.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.ActiveSequence is { } enclosing && enclosing.ContainsGroup(group) && !runs.Contains(enclosing))
            {
                runs.Add(enclosing);
            }
        }

        return runs;
    }

    private void CancelAllRuns(bool force = false)
    {
        List<SequenceRun> runs;
        lock (_sync)
        {
            runs = ActiveRuns();
        }

        foreach (SequenceRun run in runs)
        {
            run.Cancel(force);
        }
    }

    /// <summary>
    /// True if the command is queued, or is the current or a pending step of an active run. With a <paramref name="view"/>, a
    /// queued command does not count when a run it ends contains it, and runs it ends do not count. Caller holds <c>_sync</c>.
    /// </summary>
    private bool IsBusyCommand(CommandEntry entry, RestartView? view = null) =>
        (entry.IsQueued && (view is null || !view.Ending.Any(run => run.Contains(entry))))
        || ActiveRuns(view).Any(run => run.Contains(entry))
        || IsReservedSequentialGroup(entry.Group, view);

    /// <summary>
    /// Sequential groups planned by another run are reserved: their commands are busy. With a
    /// <paramref name="view"/>, runs it ends do not reserve anything. Caller holds <c>_sync</c>.
    /// </summary>
    private bool IsReservedSequentialGroup(GroupEntry group, RestartView? view = null) =>
        group.Mode == GroupMode.Sequential && ActiveRuns(view).Any(run => run.ContainsGroup(group));

    private static string BusyMessage(CommandEntry entry) =>
        $"Cannot start '{entry.Spec.Name}': it is part of a running sequence.";

    /// <summary>
    /// The group of the targets. Throws when targets were removed, span several groups, or are not distinct commands in the
    /// order of their group's file order.
    /// </summary>
    private GroupEntry? GroupOf(IReadOnlyList<CommandEntry> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count == 0)
        {
            return null;
        }

        lock (_sync)
        {
            // Validate the full request before callers can mutate process, queue, or log state.
            foreach (CommandEntry entry in targets)
            {
                EnsureOwned(entry);
            }

            GroupEntry group = targets[0].Group;
            foreach (CommandEntry entry in targets)
            {
                if (!ReferenceEquals(entry.Group, group))
                {
                    throw new ArgumentException("All targets must belong to the same group.", nameof(targets));
                }
            }

            // One pass over the group's commands in file order: each target must be found after the previous one. A repeated
            // target cannot be matched again, so it is rejected too.
            int next = 0;
            for (int position = 0; position < group.Commands.Count && next < targets.Count; position++)
            {
                if (ReferenceEquals(group.Commands[position], targets[next]))
                {
                    next++;
                }
            }

            if (next != targets.Count)
            {
                throw new ArgumentException("Targets must be distinct commands in file order.", nameof(targets));
            }

            return group;
        }
    }

    private static bool IsKillable(CommandEntry entry)
    {
        ProcessSnapshot snapshot = entry.Process.Snapshot;
        return snapshot.State == ProcessState.Stopping || (snapshot.State == ProcessState.Exited && snapshot.HasLeftovers);
    }

    private static bool IsRunningOrStopping(CommandEntry entry)
    {
        ProcessState state = entry.Process.Snapshot.State;
        return state is ProcessState.Running or ProcessState.Stopping;
    }

    /// <summary>True if a restart would start the command: it can start now, or it is running or stopping and is stopped first.</summary>
    private static bool WillStartAfterStop(CommandEntry entry) => entry.Process.CanStart || IsRunningOrStopping(entry);

    /// <summary>
    /// What a restart clears before it starts, for predicting its refusals: the runs it ends (they are not counted as active)
    /// and the commands it stops (running or stopping ones that do not block a start). Only the input prediction passes one;
    /// every other caller sees the session as it is.
    /// </summary>
    private sealed record RestartView(IReadOnlyCollection<SequenceRun> Ending, IReadOnlySet<CommandEntry> Stopped);

    private static readonly IReadOnlyDictionary<string, string> NoInputs = new Dictionary<string, string>();

    private static readonly IReadOnlyList<InputRequest> NoRequests = Array.Empty<InputRequest>();

    /// <summary>A private copy of the input values, so that a running action does not see later changes. Null means no values.</summary>
    private static IReadOnlyDictionary<string, string> Freeze(IReadOnlyDictionary<string, string>? inputs) =>
        inputs is null ? NoInputs : new Dictionary<string, string>(inputs);

    /// <summary>The launch values of a start: a private copy of the input values, and the script values (null means none).</summary>
    private static LaunchValues FreezeLaunch(IReadOnlyDictionary<string, string>? inputs, ScriptValues? scripts) =>
        new(Freeze(inputs), scripts ?? ScriptValues.Empty);

    /// <summary>
    /// The distinct inputs the commands need, in first-seen order: for each command, those of its arguments, its stdin JSON and its environment
    /// scripts' arguments, then those of the env values of its file, its ancestor groups (outermost first) and its own env (see
    /// <see cref="LaunchTexts"/>). An input is hidden when, for a command that uses it, a <c>secret</c> entry <c>input:NAME</c> is declared at the
    /// command, a group above it or its file (see <see cref="SecretEntries"/>); it is hidden when any command that uses it hides it.
    /// </summary>
    private static IReadOnlyList<InputRequest> RequestsFor(IEnumerable<CommandEntry> commands)
    {
        List<CommandEntry> list = commands.ToList();
        IReadOnlyList<InputRequest> requests = Placeholders.Requests(list.SelectMany(LaunchTextsOf));

        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (CommandEntry command in list)
        {
            HashSet<string> secretInputs = SecretInputNamesOf(command);
            if (secretInputs.Count == 0)
            {
                continue;
            }

            foreach (InputRequest request in Placeholders.Requests(LaunchTextsOf(command)))
            {
                if (secretInputs.Contains(request.Name))
                {
                    hidden.Add(request.Name);
                }
            }
        }

        return requests.Select(request => hidden.Contains(request.Name) ? request with { Hidden = true } : request).ToList();
    }

    /// <summary>The texts of a command's launch that may use input placeholders (see <see cref="LaunchTexts"/>).</summary>
    private static IEnumerable<string> LaunchTextsOf(CommandEntry command) =>
        LaunchTexts(command.Source.EnvLevels, command.Group.SpecChain(), command.Spec, OwnerArgs(command));

    /// <summary>
    /// The names of the inputs that the <c>secret</c> entries <c>input:NAME</c> of a command's file, of the groups above it and of the command
    /// itself declare as secret. Matched exactly, as input names are.
    /// </summary>
    private static HashSet<string> SecretInputNamesOf(CommandEntry command)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        AddSecretInputs(command.Source.Secret, names);
        foreach (GroupSpec group in command.Group.SpecChain())
        {
            AddSecretInputs(group.Secret, names);
        }

        AddSecretInputs(command.Spec.Secret, names);
        return names;

        static void AddSecretInputs(IEnumerable<string>? entries, HashSet<string> into)
        {
            foreach (string entry in entries ?? Array.Empty<string>())
            {
                if (SecretEntries.IsInput(entry))
                {
                    into.Add(SecretEntries.InputName(entry));
                }
            }
        }
    }

    /// <summary>
    /// The texts of a launch that are expanded at launch and may use input placeholders: the command's arguments, then its stdin JSON values
    /// (unexpanded), then the arguments of its environment scripts (<paramref name="ownerArgs"/>), then the non-null env values of the file level
    /// (following the imports of a base file's values too, see <see cref="EnvLevel.ImportFrom"/>), then those of each group above the command
    /// (outermost first), then those of the command's own env.
    /// </summary>
    private static IEnumerable<string> LaunchTexts(
        IReadOnlyList<EnvLevel> fileLevels,
        IReadOnlyList<GroupSpec> groups,
        CommandSpec command,
        IEnumerable<string> ownerArgs)
    {
        foreach (string arg in command.Args)
        {
            yield return arg;
        }

        if (command.StdinJson is not null)
        {
            foreach (string value in command.StdinJson.Values)
            {
                yield return value;
            }
        }

        foreach (string arg in ownerArgs)
        {
            yield return arg;
        }

        foreach (string text in LevelTexts(fileLevels))
        {
            yield return text;
        }

        foreach (GroupSpec group in groups)
        {
            if (group.Env is null)
            {
                continue;
            }

            foreach (string? value in group.Env.Values)
            {
                if (value is not null)
                {
                    yield return value;
                }
            }
        }

        foreach (string? value in command.Env.Values)
        {
            if (value is not null)
            {
                yield return value;
            }
        }
    }

    /// <summary>
    /// The non-null values of the levels, and of the levels they import, in order. A literal level (a script's output) is not text the
    /// user writes, so it is skipped: it is never expanded.
    /// </summary>
    private static IEnumerable<string> LevelTexts(IEnumerable<EnvLevel> levels)
    {
        foreach (EnvLevel level in levels.Where(level => !level.Literal))
        {
            foreach (string? value in level.Env.Values)
            {
                if (value is not null)
                {
                    yield return value;
                }
            }

            if (level.ImportFrom is not null)
            {
                foreach (string text in LevelTexts(level.ImportFrom))
                {
                    yield return text;
                }
            }
        }
    }

    /// <summary>The commands planned at or below the steps, in order.</summary>
    private static List<CommandEntry> CollectCommands(IEnumerable<PlanNode> steps)
    {
        var commands = new List<CommandEntry>();
        foreach (PlanNode step in steps)
        {
            step.CollectCommands(commands);
        }

        return commands;
    }
}
