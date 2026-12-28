using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace ProcessProbe;

/// <summary>One elevated read: a copy of this program started by runas sends the command lines and users over a pipe, and exits.</summary>
[SupportedOSPlatform("windows")]
internal static class UacProbe
{
    internal static async Task Run()
    {
        string name = "cmdr-probe-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
        string path = Environment.ProcessPath!;
        var start = new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory };
        if (System.IO.Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(System.IO.Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
        foreach (string arg in new[] { "--helper", name, Environment.ProcessId.ToString() }) start.ArgumentList.Add(arg);

        var clock = Stopwatch.StartNew();
        Process helper;
        try { helper = Process.Start(start) ?? throw new IOException("No helper process."); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Console.WriteLine("UAC was cancelled (error 1223)"); return; }
        using (helper)
        {
            Console.WriteLine($"Helper started after {clock.Elapsed.TotalSeconds:0.0} s, the prompt included");
            clock.Restart();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var connected = pipe.WaitForConnectionAsync(limit.Token);
            if (await Task.WhenAny(connected, helper.WaitForExitAsync(limit.Token)) != connected && !connected.IsCompleted)
            {
                Console.WriteLine(helper.HasExited ? $"The helper exited with {helper.ExitCode} before it connected" : "The helper did not connect in 30 s");
                return;
            }

            await connected;
            bool verified = GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint client) != 0 && client == helper.Id;
            Console.WriteLine($"The pipe's client is the helper: {verified}");
            if (!verified) return;
            using var reader = new BinaryReader(pipe);
            string sid = reader.ReadString();
            using (var me = WindowsIdentity.GetCurrent()) Console.WriteLine($"Same account: {sid == me.User?.Value}");
            foreach (string pass in new[] { "Administrator", "With the debug privilege" })
            {
                int count = reader.ReadInt32(), commands = 0, users = 0;
                long bytes = 0;
                for (int i = 0; i < count; i++)
                {
                    string command = reader.ReadString(), user = reader.ReadString();
                    if (command.Length > 0) commands++;
                    if (user.Length > 0) users++;
                    bytes += command.Length;
                }

                Console.WriteLine($"{pass}: {count} processes, {commands} command lines ({bytes} characters), {users} users");
            }

            Console.WriteLine($"Read and sent in {clock.Elapsed.TotalMilliseconds:0} ms");
            await helper.WaitForExitAsync(limit.Token);
            Console.WriteLine($"Helper exit code {helper.ExitCode}");
        }
    }

    internal static int Help(string name, int parent)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut);
            pipe.Connect(10000);
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint server) == 0 || server != parent) return 3;
            using var writer = new BinaryWriter(pipe);
            using (var me = WindowsIdentity.GetCurrent()) writer.Write(me.User?.Value ?? "");
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1) Process.EnterDebugMode();
                var rows = WindowsProbe.List().Where(r => r.Pid > 4).ToList();
                writer.Write(rows.Count);
                foreach (var row in rows)
                {
                    writer.Write(WindowsProbe.CommandLine(row.Pid).Text ?? "");
                    writer.Write(WindowsProbe.User(row.Pid).Sid ?? "");
                }
            }

            writer.Flush();
            pipe.WaitForPipeDrain();
            return 0;
        }
        catch (Exception) { return 1; }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern int GetNamedPipeClientProcessId(nint pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern int GetNamedPipeServerProcessId(nint pipe, out uint pid);
}
