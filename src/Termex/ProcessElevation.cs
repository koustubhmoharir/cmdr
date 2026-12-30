using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Processes.Core;

namespace Termex;

/// <summary>The user did not approve the administrator process.</summary>
internal sealed class ElevationCancelledException() : IOException(Text)
{
    internal const string Text = "Administrator request cancelled.";
}

// One elevated copy of termex for each request on processes of Windows. The copy has no UI, configuration file or IPC endpoint, and
// starts nothing. It answers over a named pipe of the termex that started it.
internal static class ProcessElevation
{
    internal const string Flag = "--windows-processes";
    private const string PipePrefix = "termex-", TooMany = "Too many processes for one request.";
    private const int PipeDigits = 32, LongestCommandLine = 30000;
    private const int InvalidParameter = 87, OtherServer = 3, Failed = 1;
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(10), AnswerLimit = TimeSpan.FromSeconds(30);

    internal sealed record Request(string Verb, string Pipe, int Server, IReadOnlyList<ProcessKey> Keys);

    private static bool ValidVerb(string verb) => verb is "end" or "force" or "read" or "read-all";

    private static bool Number<T>(string text, out T value) where T : struct, System.Numerics.INumberBase<T> =>
        T.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>The request of the arguments, or null when anything in them is not as expected.</summary>
    internal static Request? Parse(string[] args)
    {
        if (args is not [Flag, var verb, var pipe, var server, .. var items] || !ValidVerb(verb)
            || pipe.Length != PipePrefix.Length + PipeDigits || !pipe.StartsWith(PipePrefix, StringComparison.Ordinal)
            || !pipe[PipePrefix.Length..].All(char.IsAsciiHexDigit)
            || !Number(server, out int id) || id <= 0
            || items.Length > ElevatedFormat.MaxKeys || (verb == "read-all") != (items.Length == 0))
            return null;

        var keys = new List<ProcessKey>(items.Length);
        foreach (string item in items)
        {
            var parts = item.Split(':');
            if (parts.Length != 2 || !Number(parts[0], out int pid) || !Number(parts[1], out long created))
                return null;
            keys.Add(new("", pid, created));
        }

        return new(verb, pipe, id, keys);
    }

    /// <summary>The start of the copy. The processes of "read-all" are not named, as it reads all of them.</summary>
    /// <exception cref="InvalidOperationException">The processes are too many for one command line.</exception>
    internal static ProcessStartInfo Command(string path, string? assembly, string verb, string pipe, int server, IReadOnlyList<ProcessKey> keys)
    {
        if (!Path.IsPathFullyQualified(path) || !ValidVerb(verb) || keys.Any(key => key.System.Length != 0 || key.Pid < 0 || key.Started < 0))
            throw new ArgumentException("Invalid process request.");
        if (verb == "read-all")
            keys = [];
        else if (keys.Count > ElevatedFormat.MaxKeys)
            throw new InvalidOperationException(TooMany);

        var start = ServiceElevation.Copy(path, assembly);
        foreach (string argument in (ReadOnlySpan<string>)[Flag, verb, pipe, server.ToString(CultureInfo.InvariantCulture)])
            start.ArgumentList.Add(argument);
        foreach (var key in keys)
            start.ArgumentList.Add(string.Create(CultureInfo.InvariantCulture, $"{key.Pid}:{key.Started}"));

        // Each with a space and, at most, two quotes.
        if (path.Length + 3 + start.ArgumentList.Sum(argument => argument.Length + 3) > LongestCommandLine)
            throw new InvalidOperationException(TooMany);
        return start;
    }

    /// <summary>The copy's side, started by <see cref="Program"/>.</summary>
    internal static int Execute(string[] args) => !OperatingSystem.IsWindows() || Parse(args) is not { } request
        ? InvalidParameter
        : Serve(request, WindowsPipes.ServerProcessId, asked => WindowsElevated.Answer(asked.Verb, asked.Keys));

    // Nothing is done, and nothing sent, unless the pipe is that of the process named in the request.
    internal static int Serve(Request request, Func<SafePipeHandle, int?> serverId, Func<Request, byte[]> work)
    {
        try
        {
            // The server cannot act as the administrator that connects to it.
            using var pipe = new NamedPipeClientStream(".", request.Pipe, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(ConnectLimit);
            if (serverId(pipe.SafePipeHandle) != request.Server)
                return OtherServer;
            pipe.Write(work(request));
            pipe.Flush();
            if (OperatingSystem.IsWindows())
                pipe.WaitForPipeDrain();
            return 0;
        }
        catch (Exception)
        {
            return Failed;
        }
    }

    /// <summary>Makes the pipe, starts the copy and receives its answer.</summary>
    /// <param name="start">Starts the copy, which can wait for the user, and gives its PID and its exit code.</param>
    /// <param name="clientId">The PID of the process that connected.</param>
    /// <param name="limit">The time from the start of the copy to its whole answer.</param>
    internal static async Task<byte[]> ReceiveAsync(string name, Func<(int Id, Task<int> Exit)> start, Func<SafePipeHandle, int?> clientId,
        TimeSpan limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Not CurrentUserOnly: another account can be the administrator that approves.
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
        // Also while the start waits for the user: a copy that is approved after that finds no pipe, and does nothing.
        using var giveUp = ct.Register(pipe.Dispose);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var connected = pipe.WaitForConnectionAsync(time.Token);
        var (id, exit) = start();
        ct.ThrowIfCancellationRequested();
        time.CancelAfter(limit);
        try
        {
            if (await Task.WhenAny(connected, exit) != connected && !connected.IsCompleted)
                throw new IOException($"The administrator process ended with code {await exit} before it answered.");
            await connected;
            if (clientId(pipe.SafePipeHandle) != id)
                throw new IOException("Another process answered in place of the administrator process.");

            var header = new byte[ElevatedFormat.HeaderLength];
            await pipe.ReadExactlyAsync(header, time.Token);
            var answer = new byte[header.Length + ElevatedFormat.BodyLength(header)];
            header.CopyTo(answer, 0);
            await pipe.ReadExactlyAsync(answer.AsMemory(header.Length), time.Token);
            return answer;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"The administrator process did not answer in {limit.TotalSeconds:0} seconds.");
        }
        catch (EndOfStreamException)
        {
            throw new IOException("The administrator process gave no whole answer.");
        }
    }

    internal static async Task<byte[]> RunAsync(string verb, IReadOnlyList<ProcessKey> keys, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Only on Windows.");

        string pipe = PipePrefix + Guid.NewGuid().ToString("N");
        var start = Command(Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable."),
            Environment.GetCommandLineArgs()[0], verb, pipe, Environment.ProcessId, keys);
        return await ReceiveAsync(pipe, () => Start(start), WindowsPipes.ClientProcessId, AnswerLimit, ct);
    }

    // It waits for the UAC prompt, however long that takes.
    private static (int Id, Task<int> Exit) Start(ProcessStartInfo start)
    {
        try
        {
            var process = Process.Start(start) ?? throw new IOException("Unable to launch administrator process.");
            return (process.Id, ExitCode(process));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new ElevationCancelledException();
        }
    }

    private static async Task<int> ExitCode(Process process)
    {
        using (process)
        {
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
    }
}
