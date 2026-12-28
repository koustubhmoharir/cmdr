using System.Diagnostics;

namespace Shared.Core.Tests.Config;

/// <summary>
/// The folder .NET unpacks native libraries into, made by root in a user's home folder. The test needs root by sudo and returns early without it.
/// </summary>
public class UnpackedLibrariesTests
{
    [Fact]
    public void FolderMadeByRootInAHomeFolder_IsGivenToItsOwner()
    {
        if (!OperatingSystem.IsLinux() || LinuxNative.GetEffectiveUserId() != 0 || Environment.GetEnvironmentVariable("SUDO_UID") is not { } uid) return;

        using var dir = new TempDir();
        string home = dir.File("home");
        string outside = dir.File("outside");
        string versions = Path.Join(home, ".net", "termex");
        Directory.CreateDirectory(Path.Join(versions, "id"));
        Directory.CreateDirectory(Path.Join(home, ".net", "other"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Join(versions, "id", "lib.so"), "x");
        File.WriteAllText(Path.Join(outside, "file"), "x");
        File.CreateSymbolicLink(Path.Join(versions, "id", "link"), outside);
        Run("chown", uid, home);

        UnpackedLibraries.GiveToUser(versions);

        foreach (string item in new[] { ".net", ".net/termex", ".net/termex/id", ".net/termex/id/lib.so", ".net/termex/id/link" })
        {
            Assert.Equal(uid, Run("stat", "-c", "%u", Path.Join(home, item)));
        }

        // Neither another program's folder nor what a link names.
        Assert.Equal("0", Run("stat", "-c", "%u", Path.Join(home, ".net/other")));
        Assert.Equal("0", Run("stat", "-c", "%u", outside));
        Assert.Equal("0", Run("stat", "-c", "%u", Path.Join(outside, "file")));
    }

    private static string Run(string program, params string[] arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
        string output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }
}
