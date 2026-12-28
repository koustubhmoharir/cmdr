using System.Diagnostics;
using System.Text;

namespace Termex.Lsp;

/// <summary>The user an installation runs as when termex itself runs as root, for example by sudo.</summary>
/// <param name="Name">The login name.</param>
/// <param name="Home">The home folder, where the package manager keeps its caches.</param>
/// <param name="MakeFolder">Makes the private folder of the installation.</param>
/// <param name="GiveFolder">Gives the prepared folder to the user.</param>
public sealed record InstallUser(string Name, string Home, Action<string> MakeFolder, Action<string> GiveFolder);

public sealed record ServerInstall(string DirectoryPath, string Executable, string[] Arguments, bool GoBin = false, bool JavaScript = false)
{
    /// <summary>Runs the package manager in the folder of the installation, which is made first.</summary>
    /// <param name="token">Stops the package manager.</param>
    /// <param name="user">The user to run it as, or null for the user of this process.</param>
    public async Task RunAsync(CancellationToken token, InstallUser? user = null)
    {
        token.ThrowIfCancellationRequested();
        if (user != null)
            user.MakeFolder(DirectoryPath);
        else if (OperatingSystem.IsWindows())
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

        user?.GiveFolder(DirectoryPath);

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
        if (user != null)
        {
            // The whole process runs as the user, so its caches in the home folder are not left to root either.
            start.UserName = user.Name;
            start.Environment["HOME"] = user.Home;
            foreach (string name in OtherUsersFolders) start.Environment.Remove(name);
        }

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

    // Folders that sudo -E or root's own login may name, which the user might not be able to write.
    private static readonly string[] OtherUsersFolders = ["XDG_CACHE_HOME", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_RUNTIME_DIR"];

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
