using System.Text;
using static Shared.Core.Tests.LinuxMetadata;

namespace Shared.Core.Tests.Config;

/// <summary>ACLs, extended attributes, the temp file and the mode of a save with <see cref="AtomicFile"/>.</summary>
public class AtomicFileAttributesTests
{
    private const int Eacces = 13;
    private const int Enotsup = 95;

    [Fact]
    public void Save_KeepsTheAclAndOtherAttributes_BeforeAnyContentIsWritten()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string file = dir.File("secret");
        File.WriteAllText(file, "old");
        byte[] acl = Acl(6, group: 0, mask: 6, other: 0);
        Set(file, UnixAttributes.AccessAcl, acl);
        Set(file, "user.note", "hello"u8.ToArray());
        string inode = FileIdentity.TryGet(file)!;

        byte[]? aclOfTemp = null;
        byte[]? noteOfTemp = null;
        AtomicFile.WriteExact(file, stream =>
        {
            string temp = Directory.GetFiles(dir.Path, ".termex-*").Single();
            aclOfTemp = Get(temp, UnixAttributes.AccessAcl);
            noteOfTemp = Get(temp, "user.note");
            stream.Write("new"u8);
        });

        Assert.NotEqual(inode, FileIdentity.TryGet(file));
        Assert.Equal(acl, aclOfTemp);
        Assert.Equal("hello"u8.ToArray(), noteOfTemp);
        Assert.Equal(acl, Get(file, UnixAttributes.AccessAcl));
        Assert.Equal("hello"u8.ToArray(), Get(file, "user.note"));
    }

    [Fact]
    public void Save_RemovesTheAclThatTheTempFileInherits()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string file = dir.File("plain");
        File.WriteAllText(file, "old");
        File.SetUnixFileMode(file, Rw | UnixFileMode.GroupRead);
        Set(dir.Path, UnixAttributes.DefaultAcl, Acl(7, group: 5, mask: 7, other: 0));

        AtomicFile.WriteExact(file, "new"u8);

        Assert.Null(Get(file, UnixAttributes.AccessAcl));
        Assert.Equal(Octal("640"), Mode(file));
    }

    [Fact]
    public void Save_NewFile_KeepsTheAclItInherits()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        Set(dir.Path, UnixAttributes.DefaultAcl, Acl(7, group: 5, mask: 7, other: 0));

        AtomicFile.WriteExact(dir.File("new"), "new"u8);

        Assert.NotNull(Get(dir.File("new"), UnixAttributes.AccessAcl));
    }

    [Fact]
    public void Save_WhenTheAclCannotBeSet_WritesInPlace()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string file = dir.File("secret");
        File.WriteAllText(file, "old");
        byte[] acl = Acl(6, group: 0, mask: 6, other: 0);
        Set(file, UnixAttributes.AccessAcl, acl);
        string inode = FileIdentity.TryGet(file)!;

        UnixAttributes.SetFailure.Value = name => name == UnixAttributes.AccessAcl ? Eacces : 0;
        try
        {
            AtomicFile.WriteExact(file, "new"u8);
        }
        finally
        {
            UnixAttributes.SetFailure.Value = null;
        }

        Assert.Equal(inode, FileIdentity.TryGet(file));
        Assert.Equal(acl, Get(file, UnixAttributes.AccessAcl));
        Assert.Equal("new", File.ReadAllText(file));
        Assert.Equal(["secret"], Directory.GetFileSystemEntries(dir.Path).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(1)] // EPERM
    [InlineData(Enotsup)]
    public void Save_WhenChmodIsRefused_WritesInPlace(int errno)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string file = dir.File("config.json");
        File.WriteAllText(file, "old");
        File.SetUnixFileMode(file, Rw | UnixFileMode.GroupRead);
        string inode = FileIdentity.TryGet(file)!;

        UnixAttributes.ChmodFailure.Value = () => errno;
        try
        {
            AtomicFile.WriteExact(file, "new"u8);
        }
        finally
        {
            UnixAttributes.ChmodFailure.Value = null;
        }

        Assert.Equal(inode, FileIdentity.TryGet(file));
        Assert.Equal("new", File.ReadAllText(file));
        Assert.Equal(["config.json"], Directory.GetFileSystemEntries(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Capabilities_AreNotCopied()
    {
        Assert.False(UnixAttributes.IsCopied("security.capability"));
        Assert.False(UnixAttributes.IsCopied(UnixAttributes.AccessAcl));
        Assert.True(UnixAttributes.IsCopied("security.selinux"));
        Assert.True(UnixAttributes.IsCopied("trusted.x"));
        Assert.True(UnixAttributes.IsCopied("user.note"));
    }

    [Fact]
    public void ReplacementMode_DropsSetuidForAnotherOwner()
    {
        if (OperatingSystem.IsWindows()) return;

        UnixFileMode mode = UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.UserRead;

        Assert.Equal(UnixFileMode.SetGroup | UnixFileMode.UserRead, AtomicFile.ReplacementMode(mode, fileUid: 7, euid: 1000));
        Assert.Equal(mode, AtomicFile.ReplacementMode(mode, fileUid: 1000, euid: 1000));
        Assert.Equal(mode, AtomicFile.ReplacementMode(mode, fileUid: 7, euid: 0));
    }

    [Fact]
    public void Save_FileWithTheLongestName()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string file = dir.File(new string('n', 251) + ".txt");
        File.WriteAllText(file, "old");

        AtomicFile.WriteExact(file, "new"u8);

        Assert.Equal("new", File.ReadAllText(file));
    }

    [Fact]
    public void Save_TriesAnotherTempName_WhenOneIsTaken()
    {
        using var dir = new TempDir();
        string taken = dir.File(".termex-taken.tmp");
        File.WriteAllText(taken, "theirs");
        var names = new Queue<string>([".termex-taken.tmp", ".termex-free.tmp"]);

        AtomicFile.TempName.Value = names.Dequeue;
        try
        {
            AtomicFile.WriteExact(dir.File("config.json"), Encoding.UTF8.GetBytes("new"));
        }
        finally
        {
            AtomicFile.TempName.Value = null;
        }

        Assert.Empty(names);
        Assert.Equal("theirs", File.ReadAllText(taken));
        Assert.Equal("new", File.ReadAllText(dir.File("config.json")));
    }
}
