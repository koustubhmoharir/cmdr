using System.Globalization;
using System.Text;

namespace Processes.Core;

/// <summary>
/// Ends processes of several systems with one call: a key with a <see cref="ProcessKey.System"/> in that WSL distro, by the script
/// of <see cref="LinuxProcessEnder"/> run as root, and the others by the ender of this system. The systems are ended beside each
/// other, so that a slow one holds up no other, and the processes of each in the given order.
/// </summary>
/// <param name="own">What ends the processes of the system smgr runs on, or null when there are none to end.</param>
public sealed class WslProcessEnder(Wsl wsl, IProcessEnder? own = null) : IProcessEnder
{
    // A command line of Windows has about 32,000 characters, and a process takes at most 30 of them.
    internal const int Batch = 500;

    /// <summary>How long one run in a distro may take.</summary>
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>A result for each key, in the order of the keys.</summary>
    public async Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var results = new EndResult[keys.Count];
        var systems = Enumerable.Range(0, keys.Count).GroupBy(index => keys[index].System);
        await Task.WhenAll(systems.Select(async system =>
        {
            int[] places = [.. system];
            ProcessKey[] its = [.. places.Select(index => keys[index])];
            var ended = await (system.Key.Length == 0 ? Own(its, force, ct) : InDistro(system.Key, its, force, ct)).ConfigureAwait(false);
            for (int i = 0; i < places.Length; i++)
                results[places[i]] = ended[i];
        })).ConfigureAwait(false);
        return results;
    }

    private static EndResult[] Failed(IEnumerable<ProcessKey> keys, string message) =>
        [.. keys.Select(key => new EndResult(key, EndOutcome.Failed, message))];

    private async Task<IReadOnlyList<EndResult>> Own(ProcessKey[] keys, bool force, CancellationToken ct)
    {
        if (own is null)
            return Failed(keys, "This process cannot be ended here.");

        try
        {
            // An ender can end its processes before it returns.
            return await Task.Run(() => own.EndAsync(keys, force, ct), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(keys, ex.Message);
        }
    }

    private async Task<IReadOnlyList<EndResult>> InDistro(string distro, ProcessKey[] keys, bool force, CancellationToken ct)
    {
        if (!Wsl.IsDistroName(distro))
            return Failed(keys, "This name of a distro is not passed to wsl.exe.");

        // PID 1 ends the distro, and 0 and negative numbers stand for groups of processes.
        var valid = keys.Where(Valid).ToList();
        var answers = new Queue<EndResult>(valid.Count);
        // The braces make the shell read all of the script before it runs.
        byte[] script = Encoding.UTF8.GetBytes("{\n" + LinuxProcessEnder.Script.Replace("\r\n", "\n") + "\n}\n");
        foreach (var batch in valid.Chunk(Batch))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var result in await Run(distro, batch, script, force, ct).ConfigureAwait(false))
                answers.Enqueue(result);
        }

        return [.. keys.Select(key => Valid(key) ? answers.Dequeue() : new EndResult(key, EndOutcome.Failed, "This process cannot be ended."))];

        static bool Valid(ProcessKey key) => key.Pid > 1 && key.Started >= 0;
    }

    private async Task<IReadOnlyList<EndResult>> Run(string distro, ProcessKey[] keys, byte[] script, bool force, CancellationToken ct)
    {
        var processes = keys.Select(key => string.Create(CultureInfo.InvariantCulture, $"{key.Pid}:{key.Started}"));
        string[] arguments = [force ? "KILL" : "TERM", .. processes];
        BoundedRun.Result run;
        try
        {
            run = await BoundedRun.RunAsync(wsl.Shell(distro, arguments), script, Timeout, ct).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            return Failed(keys, ex.Message);
        }

        // What was answered before a time limit counts.
        var results = LinuxProcessEnder.ParseElevated(Wsl.Decode(run.Output), keys);
        string why = run.ExitCode is null
            ? $"wsl.exe did not answer within {Timeout.TotalSeconds:0.#} seconds."
            // wsl.exe writes its own errors to the output, and the script's output is nothing else than answers.
            : Wsl.Message(run.Error, results.All(result => result.Outcome == EndOutcome.Failed) ? run.Output : []);
        return why.Length == 0 ? results : [.. results.Select(result => result.Outcome == EndOutcome.Failed ? result with { Message = why } : result)];
    }
}
