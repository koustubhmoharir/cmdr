using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Processes.Core;

/// <summary>What a run of wsl.exe gave.</summary>
public sealed record WslOutput(int ExitCode, byte[] Output, byte[] Error);

/// <summary>Starts wsl.exe. It is apart from <see cref="Wsl"/> so that tests can stand in for it.</summary>
public interface IWslHost
{
    /// <summary>Runs wsl.exe with these arguments and its input closed.</summary>
    /// <exception cref="IOException">It cannot be started, or does not end in time.</exception>
    Task<WslOutput> RunAsync(IReadOnlyList<string> arguments, CancellationToken ct);

    /// <summary>How wsl.exe is started with these arguments, with its input, output and errors redirected.</summary>
    ProcessStartInfo Start(IReadOnlyList<string> arguments);
}

/// <summary>How a command of wsl.exe went.</summary>
/// <param name="Error">What wsl.exe said when it did not succeed, else empty.</param>
public sealed record WslResult(bool Success, string Error);

/// <summary>
/// Finds the running WSL distros and runs commands in and on them. It knows nothing of processes. It can be used from any thread.
/// </summary>
public sealed class Wsl(IWslHost host)
{
    private readonly Dictionary<string, int> _versions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The wsl.exe of Windows.</summary>
    public Wsl() : this(new WslExe()) { }

    /// <summary>
    /// Whether a distro's name can be given to wsl.exe: a name is what wsl.exe printed, and could else be taken for an option.
    /// </summary>
    public static bool IsDistroName(string name) =>
        name.Length > 0 && name[0] != '-' && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    /// <summary>
    /// The running distros of WSL 2, in the order of wsl.exe. The processes of a distro of WSL 1 are in the list of Windows
    /// already. Call it only while a virtual machine runs: without WSL, wsl.exe offers to install it.
    /// </summary>
    /// <exception cref="IOException">wsl.exe cannot be started, or does not end in time.</exception>
    public async Task<IReadOnlyList<string>> RunningAsync(CancellationToken ct)
    {
        var listed = await host.RunAsync(["--list", "--running", "--quiet"], ct).ConfigureAwait(false);
        // No running distro is a message and an exit code.
        if (listed.ExitCode != 0)
            return [];

        var names = Lines(Decode(listed.Output)).Where(IsDistroName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool unknown;
        lock (_versions)
            unknown = !names.TrueForAll(_versions.ContainsKey);
        if (unknown)
        {
            var verbose = await host.RunAsync(["--list", "--verbose"], ct).ConfigureAwait(false);
            if (verbose.ExitCode == 0)
            {
                lock (_versions)
                {
                    foreach (var (name, version) in ParseVersions(Decode(verbose.Output)))
                        _versions[name] = version;
                }
            }
        }

        lock (_versions)
            return names.Where(name => _versions.GetValueOrDefault(name) == 2).ToList();
    }

    /// <summary>How a /bin/sh that reads its script from its input is started in a distro, as root.</summary>
    /// <param name="arguments">The arguments of the script.</param>
    /// <exception cref="ArgumentException">The name is not one of a distro.</exception>
    public ProcessStartInfo Shell(string distro, params IReadOnlyList<string> arguments) =>
        IsDistroName(distro)
            ? host.Start(["-d", distro, "-u", "root", "--cd", "/", "--exec", "/bin/sh", "-s", .. arguments])
            : throw new ArgumentException("Not a name of a distro.", nameof(distro));

    /// <summary>Stops a distro. Nothing in it gets a chance to save.</summary>
    public Task<WslResult> TerminateAsync(string distro, CancellationToken ct) =>
        IsDistroName(distro)
            ? CommandAsync(["--terminate", distro], ct)
            : Task.FromResult(new WslResult(false, "This name of a distro is not passed to wsl.exe."));

    /// <summary>Stops all distros and the virtual machine.</summary>
    public Task<WslResult> ShutDownAsync(CancellationToken ct) => CommandAsync(["--shutdown"], ct);

    private async Task<WslResult> CommandAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        try
        {
            var result = await host.RunAsync(arguments, ct).ConfigureAwait(false);
            if (result.ExitCode == 0)
                return new(true, "");

            // wsl.exe writes its own errors to the output.
            string error = Message(result.Error, result.Output);
            return new(false, error.Length > 0 ? error : $"wsl.exe ended with exit code {result.ExitCode}.");
        }
        catch (IOException ex)
        {
            return new(false, ex.Message);
        }
    }

    /// <summary>The texts of two streams as one message.</summary>
    internal static string Message(byte[] error, byte[] output) =>
        string.Join(' ', Lines(Decode(error)).Concat(Lines(Decode(output))));

    /// <summary>The text of wsl.exe: UTF-8 with WSL_UTF8 set, and UTF-16 from a wsl.exe that is too old to know it.</summary>
    internal static string Decode(byte[] bytes)
    {
        ReadOnlySpan<byte> text = bytes;
        if (text.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            return Encoding.Unicode.GetString(text[2..]);
        if (text.StartsWith(Encoding.UTF8.Preamble))
            return Encoding.UTF8.GetString(text[3..]);
        // UTF-16 has a zero in the line breaks at least.
        return text.Contains((byte)0) ? Encoding.Unicode.GetString(text) : Encoding.UTF8.GetString(text);
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    // "* Name State Version", where the heading and the state can be translated.
    private static IEnumerable<(string Name, int Version)> ParseVersions(string text)
    {
        foreach (string line in Lines(text))
        {
            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            int first = tokens.Length > 0 && tokens[0] == "*" ? 1 : 0;
            if (tokens.Length > first + 1 && int.TryParse(tokens[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int version))
                yield return (tokens[first], version);
        }
    }
}

/// <summary>Starts the wsl.exe in the system folder.</summary>
internal sealed class WslExe(string? path = null) : IWslHost
{
    private readonly string _path = path ?? Path.Combine(Environment.SystemDirectory, "wsl.exe");

    /// <summary>How long a run may take.</summary>
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(20);

    public ProcessStartInfo Start(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(_path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        start.Environment["WSL_UTF8"] = "1";
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }

    public async Task<WslOutput> RunAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var run = await BoundedRun.RunAsync(Start(arguments), default, Timeout, ct).ConfigureAwait(false);
        return run.ExitCode is { } code
            ? new WslOutput(code, run.Output, run.Error)
            : throw new IOException($"wsl.exe did not end within {Timeout.TotalSeconds:0.#} seconds.");
    }
}

/// <summary>Runs a program to its end, with an input that is closed after it was written, and a time limit.</summary>
internal static class BoundedRun
{
    private const int MaxKept = 1024 * 1024;

    /// <param name="ExitCode">Null when the program did not end in time and was killed.</param>
    internal readonly record struct Result(int? ExitCode, byte[] Output, byte[] Error);

    /// <exception cref="IOException">The program cannot be started.</exception>
    internal static Task<Result> RunAsync(ProcessStartInfo start, ReadOnlyMemory<byte> input, TimeSpan timeout, CancellationToken ct) =>
        // Away from the caller, as starting a program takes a moment.
        Task.Run(async () =>
        {
            Process process;
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("No process was started.");
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                throw new IOException($"Cannot start {Path.GetFileName(start.FileName)}: {ex.Message}", ex);
            }

            using (process)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(timeout);
                var output = new MemoryStream();
                var error = new MemoryStream();
                var copies = Task.WhenAll(Keep(process.StandardOutput.BaseStream, output, limit.Token),
                    Keep(process.StandardError.BaseStream, error, limit.Token));
                int? code = null;
                try
                {
                    await Task.Run(() => Send(process, input, limit.Token), limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
                    await copies.WaitAsync(limit.Token).ConfigureAwait(false);
                    await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                    code = process.ExitCode;
                }
                catch (OperationCanceledException)
                {
                    ct.ThrowIfCancellationRequested();
                }
                finally
                {
                    Kill(process);
                }

                return new Result(code, Taken(output), Taken(error));
            }
        }, ct);

    private static async Task Send(Process process, ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        try
        {
            var stream = process.StandardInput.BaseStream;
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(input, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        // A program that ended without reading says why in its output.
        catch (IOException) { }
    }

    private static async Task Keep(Stream from, MemoryStream to, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            int count;
            while ((count = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                lock (to)
                    to.Write(buffer, 0, (int)Math.Min(count, MaxKept - to.Length));
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    private static byte[] Taken(MemoryStream stream)
    {
        lock (stream)
            return stream.ToArray();
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
