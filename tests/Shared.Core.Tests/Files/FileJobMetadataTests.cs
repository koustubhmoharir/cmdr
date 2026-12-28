using Shared.Core;
using static Shared.Core.Tests.LinuxMetadata;

namespace Shared.Core.Tests.Files;

/// <summary>Owners, modes, ACLs, attributes, holes and flushes of copies and of moves to another file system.</summary>
[Collection("dev-shm")] // Another class fills /dev/shm, so the classes that use it do not run at the same time.
public class FileJobMetadataTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveAcrossFileSystems_KeepsGroupModeAclAndAttributes(bool batch)
    {
        if (!OperatingSystem.IsLinux() || OtherGroup() is not uint group) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/shared/f"), "f");
        Files.Write(work.At("tree/shared/run"), "run");
        byte[] acl = Acl(6, group: 0, mask: 6, other: 0);
        byte[] defaults = Acl(7, group: 5, mask: 7, other: 0);
        Set(work.At("tree/shared/f"), UnixAttributes.AccessAcl, acl);
        Set(work.At("tree/shared/f"), "user.note", "hello"u8.ToArray());
        Set(work.At("tree/shared"), "user.folder", "there"u8.ToArray());
        SetGroup(work.At("tree/shared/f"), group);
        SetGroup(work.At("tree/shared/run"), group);
        File.SetUnixFileMode(work.At("tree/shared/run"), UnixFileMode.SetUser | UnixFileMode.SetGroup | Rwx);
        File.CreateSymbolicLink(work.At("tree/shared/link"), "f");
        SetGroup(work.At("tree/shared/link"), group);
        SetGroup(work.At("tree/shared"), group);
        File.SetUnixFileMode(work.At("tree/shared"), Rwx | UnixFileMode.SetGroup | UnixFileMode.StickyBit);
        Set(work.At("tree/shared"), UnixAttributes.DefaultAcl, defaults);
        Directory.CreateDirectory(shm.At("dst"));

        FileJobResult result = batch
            ? Job.Move([work.At("tree")], shm.At("dst"), new BatchHost())
            : Job.Move([work.At("tree")], shm.At("dst"));

        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(work.At("tree")));
        string moved = shm.At("dst/tree/shared");
        Assert.Equal(group, Gid(moved));
        Assert.Equal((int)(Rwx | UnixFileMode.SetGroup | UnixFileMode.StickyBit), Mode(moved));
        Assert.Equal("there"u8.ToArray(), Get(moved, "user.folder"));
        Assert.Equal(defaults, Get(moved, UnixAttributes.DefaultAcl));
        Assert.Equal(group, Gid(Path.Join(moved, "f")));
        Assert.Equal(acl, Get(Path.Join(moved, "f"), UnixAttributes.AccessAcl));
        Assert.Equal("hello"u8.ToArray(), Get(Path.Join(moved, "f"), "user.note"));
        Assert.Equal(group, Gid(Path.Join(moved, "run")));
        Assert.Equal((int)(UnixFileMode.SetUser | UnixFileMode.SetGroup | Rwx), Mode(Path.Join(moved, "run")));
        Assert.Equal(group, Gid(Path.Join(moved, "link")));
    }

    // A root move gives the source's owner, not the one that a new item would get.
    [Fact]
    public void MoveAcrossFileSystems_OwnerOfTheSource_WinsOverTheOwnerOfANewItem()
    {
        if (!OperatingSystem.IsLinux() || OtherGroup() is not uint group) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/f"), "f");
        uint primary = LinuxNative.GetEffectiveGroupId();
        Directory.CreateDirectory(shm.At("dst"));

        UnixOwnership.NewItemOwnerOverride.Value = (LinuxNative.GetEffectiveUserId(), group);
        try
        {
            Assert.Empty(Job.Move([work.At("tree")], shm.At("dst")).Errors);
        }
        finally
        {
            UnixOwnership.NewItemOwnerOverride.Value = null;
        }

        Assert.Equal(primary, Gid(shm.At("dst/tree")));
        Assert.Equal(primary, Gid(shm.At("dst/tree/f")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MovedFolder_HasTheSourcesGroupAndMode_WhileFilled_AndAfterACancel(bool batch, bool cancel)
    {
        if (!OperatingSystem.IsLinux() || OtherGroup() is not uint group) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/a"), "a");
        Files.Write(work.At("tree/b"), "b");
        SetGroup(work.At("tree"), group);
        File.SetUnixFileMode(work.At("tree"), Rwx | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        Directory.CreateDirectory(shm.At("dst"));
        using var stop = new CancellationTokenSource();
        var seen = new List<(uint Group, int Mode)>();
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path != work.At("tree/b")) return;
                seen.Add((Gid(shm.At("dst/tree")), Mode(shm.At("dst/tree"))));
                if (cancel) stop.Cancel();
            },
        };

        FileJobResult result = Job.Move([work.At("tree")], shm.At("dst"), batch ? new BatchHost() : null, progress, stop.Token);

        Assert.Empty(result.Errors);
        Assert.Equal([(group, Octal("750"))], seen);
        Assert.Equal(cancel, result.Cancelled);
        Assert.Equal(group, Gid(shm.At("dst/tree")));
        Assert.Equal(Octal("750"), Mode(shm.At("dst/tree")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovedFolder_ThatItsOwnerCannotWrite_IsFilled_AndEndsAsTheSource(bool batch)
    {
        if (!Files.CanTestPermissions) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/f"), "f");
        File.SetUnixFileMode(work.At("tree"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Directory.CreateDirectory(shm.At("dst"));
        var seen = new List<int>();
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path == work.At("tree/f")) seen.Add(Mode(shm.At("dst/tree")));
            },
        };

        Job.Move([work.At("tree")], shm.At("dst"), batch ? new BatchHost() : null, progress);

        Assert.Equal([(int)Rwx], seen);
        Assert.Equal("f", Files.Read(shm.At("dst/tree/f")));
        Assert.Equal(Octal("500"), Mode(shm.At("dst/tree")));
        File.SetUnixFileMode(shm.At("dst/tree"), Rwx);
    }

    // The folder has its group, setgid and default ACL before its children are created, which must not show on them.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MovedFolder_ChildrenGetNothingFromIt_ButKeepTheSetgidOfTheDestination(bool batch, bool sharedDestination)
    {
        if (!OperatingSystem.IsLinux() || OtherGroup() is not uint group) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/plain/inner/f"), "f");
        Files.Write(work.At("tree/f"), "f");
        UnixFileMode open = Rwx | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        File.SetUnixFileMode(work.At("tree/plain"), open);
        File.SetUnixFileMode(work.At("tree/plain/inner"), open);
        uint primary = LinuxNative.GetEffectiveGroupId();
        SetGroup(work.At("tree"), group);
        File.SetUnixFileMode(work.At("tree"), open | UnixFileMode.SetGroup);
        Set(work.At("tree"), UnixAttributes.DefaultAcl, Acl(7, group: 5, mask: 7, other: 0));
        Directory.CreateDirectory(shm.At("dst"));
        if (sharedDestination) File.SetUnixFileMode(shm.At("dst"), Rwx | UnixFileMode.SetGroup);
        int shared = sharedDestination ? (int)UnixFileMode.SetGroup : 0;

        FileJobResult result = Job.Move([work.At("tree")], shm.At("dst"), batch ? new BatchHost() : null);

        Assert.Empty(result.Errors);
        Assert.Equal((int)(open | UnixFileMode.SetGroup), Mode(shm.At("dst/tree")));
        foreach (string folder in new[] { "dst/tree/plain", "dst/tree/plain/inner" })
        {
            Assert.Equal(primary, Gid(shm.At(folder)));
            Assert.Equal((int)open | shared, Mode(shm.At(folder)));
            Assert.Null(Get(shm.At(folder), UnixAttributes.AccessAcl));
            Assert.Null(Get(shm.At(folder), UnixAttributes.DefaultAcl));
        }

        Assert.Equal(primary, Gid(shm.At("dst/tree/f")));
        Assert.Null(Get(shm.At("dst/tree/f"), UnixAttributes.AccessAcl));
        Assert.Null(Get(shm.At("dst/tree/plain/inner/f"), UnixAttributes.AccessAcl));
    }

    [Fact]
    public void OwnerWaits_OnlyWhereRootMovesAnotherUsersFolder()
    {
        Assert.True(FileJobRun.OwnerWaits(euid: 0, sourceUid: 1000));
        Assert.False(FileJobRun.OwnerWaits(euid: 0, sourceUid: 0));
        Assert.False(FileJobRun.OwnerWaits(euid: 1000, sourceUid: 1001));
    }

    [Fact]
    public void MovedMode_KeepsSpecialBitsOnlyForTheSameOwners_AndAFoldersSticky()
    {
        if (OperatingSystem.IsWindows()) return;

        UnixFileMode all = UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.StickyBit | UnixFileMode.UserRead;

        Assert.Equal(all, FileJobRun.MovedMode(all, sameOwners: true, folder: false));
        Assert.Equal(UnixFileMode.UserRead, FileJobRun.MovedMode(all, sameOwners: false, folder: false));
        Assert.Equal(UnixFileMode.StickyBit | UnixFileMode.UserRead, FileJobRun.MovedMode(all, sameOwners: false, folder: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_OfAnItemWithAnAcl_TakesTheGroupsOwnBits_NotTheMask(bool batch)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        Files.Write(work.At("src/tree/f"), "f");
        Set(work.At("src/tree/f"), UnixAttributes.AccessAcl, Acl(6, group: 0, mask: 6, other: 0));
        Set(work.At("src/tree"), UnixAttributes.AccessAcl, Acl(7, group: 5, mask: 7, other: 0));
        Directory.CreateDirectory(work.At("dst"));

        FileJobResult result = batch
            ? Job.Copy([work.At("src/tree")], work.At("dst"), new BatchHost())
            : Job.Copy([work.At("src/tree")], work.At("dst"));

        Assert.Empty(result.Errors);
        Assert.Equal(Octal("600"), Mode(work.At("dst/tree/f")));
        Assert.Equal(Octal("750"), Mode(work.At("dst/tree")));
    }

    [Theory]
    [InlineData(FileJobKind.Copy, false, 1)]
    [InlineData(FileJobKind.Copy, true, 95)]
    [InlineData(FileJobKind.Move, false, 95)]
    [InlineData(FileJobKind.Move, true, 1)]
    public void CopyAndMove_GoOn_WhereChmodIsRefused(FileJobKind kind, bool batch, int errno)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/sub/f"), "f");
        Files.Write(work.At("one"), "1");
        File.SetUnixFileMode(work.At("one"), Rwx);
        File.SetUnixFileMode(work.At("tree/sub/f"), Rwx);
        File.SetUnixFileMode(work.At("tree/sub"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Directory.CreateDirectory(shm.At("dst"));

        FileJobResult result;
        UnixAttributes.ChmodFailure.Value = () => errno;
        try
        {
            result = Job.Run(kind, [work.At("one"), work.At("tree")], shm.At("dst"), batch ? new BatchHost() : null);
        }
        finally
        {
            UnixAttributes.ChmodFailure.Value = null;
        }

        // The source that cannot be emptied, a read-only folder, is the only thing a move may report.
        Assert.All(result.Errors, error => Assert.StartsWith(work.At("tree"), error.Path));
        Assert.Equal("1", Files.Read(shm.At("dst/one")));
        Assert.Equal("f", Files.Read(shm.At("dst/tree/sub/f")));
        Assert.False(Files.HasTempFiles(shm.At("dst")));
        if (kind == FileJobKind.Copy)
        {
            Assert.Empty(result.Errors);
        }
    }

    [Fact]
    public void SetFolderMode_DoesNotChmod_WhenTheBitsAreRight()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        Directory.CreateDirectory(work.At("d"));
        File.SetUnixFileMode(work.At("d"), Rwx | UnixFileMode.SetGroup);
        int asked = 0;
        UnixAttributes.ChmodFailure.Value = () => { asked++; return 0; };
        try
        {
            FileJobRun.SetFolderMode(work.At("d"), Rwx);
        }
        finally
        {
            UnixAttributes.ChmodFailure.Value = null;
        }

        Assert.Equal(0, asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_OfAFolderItsOwnerCanWrite_NeedsNoChmod_AndIsNeverMoreOpenThanTheSource(bool batch)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        Files.Write(work.At("src/private/f"), "f");
        File.SetUnixFileMode(work.At("src/private"), Rwx);
        Directory.CreateDirectory(work.At("dst"));
        var whileFilled = new List<int>();
        var progress = new FileJobProgress
        {
            OnCurrent = path =>
            {
                if (path is not null && path.EndsWith("/f", StringComparison.Ordinal)) whileFilled.Add(Mode(work.At("dst/private")));
            },
        };
        int folderChmods = 0;
        UnixAttributes.ChmodFailure.Value = () => { folderChmods++; return 0; };
        try
        {
            if (batch) Job.Copy([work.At("src/private")], work.At("dst"), new BatchHost(), progress);
            else Job.Copy([work.At("src/private")], work.At("dst"), progress: progress);
        }
        finally
        {
            UnixAttributes.ChmodFailure.Value = null;
        }

        Assert.Equal([(int)Rwx], whileFilled);
        Assert.Equal((int)Rwx, Mode(work.At("dst/private")));
        Assert.True(folderChmods <= 1); // the file's own mode, at most: none for the folder
    }

    [Theory]
    [InlineData(FileJobKind.Copy)]
    [InlineData(FileJobKind.Move)]
    public void SparseFile_StaysSparse(FileJobKind kind)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        const int length = 4 * 1024 * 1024;
        using (var file = new FileStream(work.At("sparse"), FileMode.CreateNew))
        {
            file.Write("start"u8);
            file.Position = length / 2;
            file.Write("middle"u8);
            file.SetLength(length); // ends in a hole
        }

        byte[] content = File.ReadAllBytes(work.At("sparse"));
        Directory.CreateDirectory(shm.At("dst"));
        var progress = new FileJobProgress();

        Assert.Empty(Job.Run(kind, [work.At("sparse")], shm.At("dst"), progress: progress).Errors);

        Assert.Equal(content, File.ReadAllBytes(shm.At("dst/sparse")));
        Assert.True(AllocatedBytes(shm.At("dst/sparse")) < length / 4);
        Assert.Equal(length, progress.BytesDone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveAcrossFileSystems_FlushesTheTargetFolder_BeforeTheSourceIsDeleted(bool batch)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var shm = OtherDevice.Create();
        if (shm is null) return;

        using var work = new Work();
        Files.Write(work.At("tree/a"), "f");
        Directory.CreateDirectory(work.At("tree/empty"));
        Directory.CreateDirectory(shm.At("dst"));
        var flushed = new List<(string Folder, bool FileThere, bool EmptyThere, bool TreeThere)>();

        FileJobRun.FolderFlushed.Value = folder => flushed.Add((folder, File.Exists(work.At("tree/a")), Directory.Exists(work.At("tree/empty")), Directory.Exists(work.At("tree"))));
        try
        {
            if (batch) Job.Move([work.At("tree")], shm.At("dst"), new BatchHost());
            else Job.Move([work.At("tree")], shm.At("dst"));
        }
        finally
        {
            FileJobRun.FolderFlushed.Value = null;
        }

        Assert.Contains(flushed, x => x.Folder == shm.At("dst/tree") && x.FileThere); // the file's new name
        Assert.Contains(flushed, x => x.Folder == shm.At("dst/tree/empty") && x.EmptyThere); // a new folder
        Assert.Contains(flushed, x => x.Folder == shm.At("dst") && x.TreeThere); // and the top folder's own entry
    }
}
