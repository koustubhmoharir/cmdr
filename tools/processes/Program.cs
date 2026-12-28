using System.Diagnostics;
using ProcessProbe;

// Measures what the Processes tab depends on (docs/processes-design.md). It reads only, and prints counts, sizes and times: no command lines, users or
// process names. The only processes it ends are its own readers.
if (args is ["--helper", var pipe, var parent]) return OperatingSystem.IsWindows() ? UacProbe.Help(pipe, int.Parse(parent)) : 2;
if (args.Any(a => a is not ("--uac" or "--idle")))
{
    Console.WriteLine("Usage: ProcessProbe [--uac] [--idle]\n  --uac   also read the withheld details as administrator (one UAC prompt)\n  --idle  also test whether a reader keeps a distro awake (about 3 minutes)");
    return 2;
}

Console.WriteLine($"{Environment.OSVersion} · {Environment.ProcessorCount} CPUs · .NET {Environment.Version}");
if (!OperatingSystem.IsWindows())
{
    Console.WriteLine("Not Windows: only the reader script is tested, on this system.");
    await WslProbe.Read("this system", local: true);
    return 0;
}

Section("Windows", WindowsProbe.Run);
if (args.Contains("--uac")) await SectionAsync("UAC", UacProbe.Run);
await SectionAsync("WSL", () => WslProbe.Run(args.Contains("--idle")));
return 0;

static void Section(string name, Action run) => SectionAsync(name, () => { run(); return Task.CompletedTask; }).GetAwaiter().GetResult();

// A failed section is a result too, and the others still run.
static async Task SectionAsync(string name, Func<Task> run)
{
    Console.WriteLine($"\n== {name}");
    var clock = Stopwatch.StartNew();
    try { await run(); }
    catch (Exception ex) { Console.WriteLine($"FAILED: {ex.GetType().Name}: {ex.Message}"); }
    Console.WriteLine($"({name}: {clock.Elapsed.TotalSeconds:0.0} s)");
}
