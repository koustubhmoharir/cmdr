using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Removing the download mark. Off Windows the path of the Zone.Identifier stream names an ordinary file beside the file, which stands for the
/// stream here; on Windows it is the stream itself.
/// </summary>
public class FileUnblockerTests
{
    private const string Internet = "[ZoneTransfer]\r\nZoneId=3\r\n";

    private static string StreamOf(string path) => path + ":Zone.Identifier";

    private static string Blocked(TempDir dir, string name)
    {
        string path = dir.File(name);
        File.WriteAllText(path, "content");
        File.WriteAllText(StreamOf(path), Internet);
        return path;
    }

    [Fact]
    public void The_mark_is_removed_and_the_file_is_left_alone()
    {
        using var dir = new TempDir();
        string path = Blocked(dir, "a.exe");
        DateTime written = File.GetLastWriteTimeUtc(path);

        Assert.Null(FileUnblocker.Unblock(path));

        Assert.False(File.Exists(StreamOf(path)));
        Assert.Equal("content", File.ReadAllText(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void A_file_without_a_mark_is_a_success()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "content");

        Assert.Null(FileUnblocker.Unblock(dir.File("a.txt")));
        Assert.Equal("content", File.ReadAllText(dir.File("a.txt")));
    }

    [Fact]
    public void A_file_that_is_gone_is_a_failure()
    {
        using var dir = new TempDir();

        Assert.Equal("does not exist", FileUnblocker.Unblock(dir.File("missing.exe")));
    }

    [Fact]
    public void A_link_unblocks_its_final_target()
    {
        using var dir = new TempDir();
        string target = Blocked(dir, "a.exe");
        File.CreateSymbolicLink(dir.File("first"), "a.exe");
        File.CreateSymbolicLink(dir.File("second"), "first");

        Assert.Null(FileUnblocker.Unblock(dir.File("second")));

        Assert.False(File.Exists(StreamOf(target)));
        Assert.Equal("content", File.ReadAllText(target));
        Assert.NotNull(new FileInfo(dir.File("second")).LinkTarget);
    }

    [Fact]
    public void A_folder_is_not_touched()
    {
        using var dir = new TempDir();
        string folder = dir.File("sub");
        Directory.CreateDirectory(folder);
        File.WriteAllText(StreamOf(folder), Internet);

        Assert.Equal("is a folder", FileUnblocker.Unblock(folder));

        Assert.True(Directory.Exists(folder));
        Assert.True(File.Exists(StreamOf(folder)));
    }

    [Fact]
    public void A_read_only_file_that_refuses_is_said_to_be_read_only()
    {
        // A folder without write permission stands for the refusal, which root does not get.
        if (!OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess) return;
        using var dir = new TempDir();
        string path = Blocked(dir, "a.exe");
        File.SetUnixFileMode(path, UnixFileMode.UserRead);
        File.SetUnixFileMode(dir.Path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Equal("is read-only", FileUnblocker.Unblock(path));
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        }
        finally
        {
            File.SetUnixFileMode(dir.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
