using System.Diagnostics;
using System.Text;

namespace Termex.Lsp;

public sealed record ServerInstall(string DirectoryPath, string Executable, string[] Arguments, bool GoBin = false, bool JavaScript = false)
{
    public async Task RunAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(DirectoryPath);
        else
            Directory.CreateDirectory(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        if (JavaScript)
        {
            string package = Path.Combine(DirectoryPath, "package.json");
            if (!File.Exists(package))
            {
                try
                {
                    await using var stream = new FileStream(package, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await using var writer = new StreamWriter(stream);
                    await writer.WriteAsync("{\"private\":true}");
                }
                catch (IOException) when (File.Exists(package)) { }
            }
        }

        var start = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = DirectoryPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in Arguments) start.ArgumentList.Add(argument);
        if (GoBin) start.Environment["GOBIN"] = DirectoryPath;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {Executable}.");
        process.StandardInput.Close();
        Task<string> stdout = DrainAsync(process.StandardOutput);
        Task<string> stderr = DrainAsync(process.StandardError);
        try
        {
            await process.WaitForExitAsync(token);
            await Task.WhenAll(stdout, stderr).WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await Task.WhenAny(Task.WhenAll(stdout, stderr), Task.Delay(TimeSpan.FromSeconds(2)));
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Installation failed (exit code {process.ExitCode}): {Executable}\n{await stderr}\n{await stdout}".Trim());
    }

    private static async Task<string> DrainAsync(StreamReader reader)
    {
        const int limit = 16 * 1024;
        var result = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer)) != 0)
        {
            result.Append(buffer, 0, count);
            if (result.Length > limit) result.Remove(0, result.Length - limit);
        }
        return result.ToString();
    }
}
