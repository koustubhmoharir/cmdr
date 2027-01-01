using System.Globalization;
using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Moves to the Trash, the set-aside answer, and the pure parts of the Trash: names, the info file and the top-directory choice. Each
/// trash test uses its own home trash under the work folder, and checks the disk afterwards.
/// </summary>
public class FileJobTrashTests
{
    private const string InfoDateFormat = "yyyy-MM-dd'T'HH:mm:ss";

    /// <summary>Runs the action with the home trash set to a fresh folder under the work folder, and then resets it.</summary>
    private static void WithHomeTrash(Work work, Action<string> body)
    {
        string home = work.At("home/Trash");
        TrashBin.HomeTrashOverride.Value = home;
        try
        {
            body(home);
        }
        finally
        {
            TrashBin.HomeTrashOverride.Value = null;
        }
    }

    [Fact]
    public void TrashFile_GoesToFiles_WithItsInfoFile()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        string source = work.At("src/a b é.txt");
        Files.Write(source, "text");
        DateTime before = DateTime.Now;

        WithHomeTrash(work, home =>
        {
            FileJobResult result = Job.Trash([source]);

            Assert.Equal(1, result.Done);
            Assert.Empty(result.Errors);
            Assert.False(Files.Exists(source));
            Assert.Equal("text", Files.Read(Path.Join(home, "files", "a b é.txt")));

            string[] lines = Files.Read(Path.Join(home, "info", "a b é.txt.trashinfo")).Split('\n');
            Assert.Equal("[Trash Info]", lines[0]);
            Assert.StartsWith("Path=", lines[1]);
            Assert.Equal(source, Uri.UnescapeDataString(lines[1]["Path=".Length..]));
            Assert.EndsWith("/a%20b%20%C3%A9.txt", lines[1]);
            Assert.StartsWith("DeletionDate=", lines[2]);
            DateTime deleted = DateTime.ParseExact(lines[2]["DeletionDate=".Length..], InfoDateFormat, CultureInfo.InvariantCulture);
            Assert.True(deleted >= before.AddSeconds(-1) && deleted <= DateTime.Now.AddSeconds(1));
        });
    }

    [Fact]
    public void TrashFolderTree_MovesAsAWhole()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        Files.Write(work.At("T/sub/b.txt"), "b");
        Directory.CreateDirectory(work.At("T/sub/empty"));

        WithHomeTrash(work, home =>
        {
            FileJobResult result = Job.Trash([work.At("T")]);

            Assert.Equal(1, result.Done);
            Assert.Empty(result.Errors);
            Assert.False(Directory.Exists(work.At("T")));
            Assert.Equal("a", Files.Read(Path.Join(home, "files", "T", "a.txt")));
            Assert.Equal("b", Files.Read(Path.Join(home, "files", "T", "sub", "b.txt")));
            Assert.True(Directory.Exists(Path.Join(home, "files", "T", "sub", "empty")));
        });
    }

    [Fact]
    public void TrashTwoItemsWithTheSameName_SecondIsNumbered()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("A/notes.txt"), "first");
        Files.Write(work.At("B/notes.txt"), "second");

        WithHomeTrash(work, home =>
        {
            FileJobResult result = Job.Trash([work.At("A/notes.txt"), work.At("B/notes.txt")]);

            Assert.Equal(2, result.Done);
            Assert.Empty(result.Errors);
            Assert.Equal("first", Files.Read(Path.Join(home, "files", "notes.txt")));
            Assert.Equal("second", Files.Read(Path.Join(home, "files", "notes.2.txt")));
            Assert.True(File.Exists(Path.Join(home, "info", "notes.2.txt.trashinfo")));
        });
    }

    [Fact]
    public void TrashSymbolicLinkToFolder_MovesTheLinkOnly()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("real/x.txt"), "x");
        File.CreateSymbolicLink(work.At("alias"), work.At("real"));

        WithHomeTrash(work, home =>
        {
            FileJobResult result = Job.Trash([work.At("alias")]);

            Assert.Equal(1, result.Done);
            Assert.Empty(result.Errors);
            Assert.False(Files.Exists(work.At("alias")));
            Assert.True(Files.IsLink(Path.Join(home, "files", "alias")));
            Assert.Equal("x", Files.Read(work.At("real/x.txt")));
        });
    }

    [Fact]
    public void TrashMissingSource_IsAnErrorAndAsksNothing()
    {
        using var work = new Work();
        var host = new ScriptedHost();

        FileJobResult result = Job.Trash([work.At("nothing")], host);

        Assert.Equal(0, result.Done);
        Assert.Contains("does not exist", result.Errors[0].Message);
        Assert.Empty(host.SetAsideAsked);
    }

    [Fact]
    public void TrashWhenTheGuardRefuses_TheFileStays()
    {
        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        var host = new ScriptedHost { Refuse = (operation, _) => operation == "delete" ? "It is the open project" : null };

        FileJobResult result = Job.Trash([work.At("T")], host);

        Assert.Equal(0, result.Done);
        Assert.Equal("It is the open project", result.Errors[0].Message);
        Assert.Equal(new[] { $"delete:{work.At("T")}" }, host.Guards);
        Assert.Equal("a", Files.Read(work.At("T/a.txt")));
    }

    [Fact]
    public void TrashSetAside_AnsweredTrue_DeletesPermanently()
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        Directory.CreateDirectory(work.At("ro"));
        File.SetUnixFileMode(work.At("ro"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        TrashBin.HomeTrashOverride.Value = work.At("ro/Trash");
        try
        {
            var host = new ScriptedHost { DeleteSetAside = _ => true };

            FileJobResult result = Job.Trash([work.At("T/a.txt")], host);

            Assert.Single(host.SetAsideAsked);
            Assert.Single(host.SetAsideAsked[0]);
            Assert.Equal(work.At("T/a.txt"), host.SetAsideAsked[0][0].Path);
            Assert.Contains("cannot go to the Trash", host.SetAsideAsked[0][0].Message);
            Assert.Empty(result.Errors);
            Assert.False(File.Exists(work.At("T/a.txt")));
            Assert.Equal(0, result.Done);
            Assert.Equal(1, result.Deleted);
            Assert.Equal(0, result.Left);
        }
        finally
        {
            TrashBin.HomeTrashOverride.Value = null;
        }
    }

    [Fact]
    public void TrashSetAside_AnsweredFalse_LeavesIt()
    {
        if (!Files.CanTestPermissions)
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        Directory.CreateDirectory(work.At("ro"));
        File.SetUnixFileMode(work.At("ro"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        TrashBin.HomeTrashOverride.Value = work.At("ro/Trash");
        try
        {
            var host = new ScriptedHost { DeleteSetAside = _ => false };

            FileJobResult result = Job.Trash([work.At("T/a.txt")], host);

            Assert.Single(host.SetAsideAsked);
            Assert.Empty(result.Errors);
            Assert.Equal("a", Files.Read(work.At("T/a.txt")));
            Assert.Equal(0, result.Done);
            Assert.Equal(0, result.Deleted);
            Assert.Equal(1, result.Left);
        }
        finally
        {
            TrashBin.HomeTrashOverride.Value = null;
        }
    }

    [Fact]
    public void TrashCancelledBeforeRun_AsksNothing()
    {
        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var host = new ScriptedHost();

        FileJobResult result = Job.Trash([work.At("T/a.txt")], host, token: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Empty(host.SetAsideAsked);
        Assert.Equal("a", Files.Read(work.At("T/a.txt")));
    }

    [Fact]
    public void TrashEverythingMoved_AsksNothing()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("T/a.txt"), "a");
        var host = new ScriptedHost();

        WithHomeTrash(work, _ =>
        {
            FileJobResult result = Job.Trash([work.At("T/a.txt")], host);

            Assert.Equal(1, result.Done);
            Assert.Empty(host.SetAsideAsked);
        });
    }

    [Theory]
    [InlineData("notes.txt", 1, "notes.txt")]
    [InlineData("notes.txt", 2, "notes.2.txt")]
    [InlineData("archive.tar.gz", 2, "archive.tar.2.gz")]
    [InlineData(".bashrc", 2, ".bashrc.2")]
    [InlineData("Makefile", 2, "Makefile.2")]
    [InlineData("notes.txt", 10, "notes.10.txt")]
    public void NumberedName_PutsTheNumberBeforeTheExtension(string name, int number, string expected)
    {
        Assert.Equal(expected, TrashBin.NumberedName(name, number));
    }

    [Fact]
    public void InfoText_HasTheSpecifiedLines()
    {
        string text = TrashBin.InfoText("/home/u/a b é.txt", new DateTime(2026, 1, 2, 3, 4, 5));

        Assert.Equal("[Trash Info]\nPath=/home/u/a%20b%20%C3%A9.txt\nDeletionDate=2026-01-02T03:04:05\n", text);
    }

    [Fact]
    public void TopdirTrash_WithStickySharedTrash_UsesTheUidFolder()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("top/.Trash"));
        File.SetUnixFileMode(work.At("top/.Trash"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.StickyBit);
        uint uid = LinuxNative.GetEffectiveUserId();

        string? chosen = TrashBin.TopdirTrash(work.At("top"), uid, out _);

        Assert.Equal(work.At($"top/.Trash/{uid}"), chosen);
        Assert.True(Directory.Exists(work.At($"top/.Trash/{uid}")));
        Assert.False(Directory.Exists(work.At($"top/.Trash-{uid}")));
    }

    [Fact]
    public void TopdirTrash_WithSharedTrashWithoutSticky_UsesTheDotTrashUidFolder()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("top/.Trash"));
        File.SetUnixFileMode(work.At("top/.Trash"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        uint uid = LinuxNative.GetEffectiveUserId();

        string? chosen = TrashBin.TopdirTrash(work.At("top"), uid, out _);

        Assert.Equal(work.At($"top/.Trash-{uid}"), chosen);
        Assert.True(Directory.Exists(work.At($"top/.Trash-{uid}")));
        Assert.False(Directory.Exists(work.At($"top/.Trash/{uid}")));
    }

    [Fact]
    public void TopdirTrash_WithSharedTrashAsLink_UsesTheDotTrashUidFolder()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("elsewhere"));
        Directory.CreateDirectory(work.At("top"));
        File.CreateSymbolicLink(work.At("top/.Trash"), work.At("elsewhere"));
        File.SetUnixFileMode(work.At("elsewhere"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.StickyBit);
        uint uid = LinuxNative.GetEffectiveUserId();

        string? chosen = TrashBin.TopdirTrash(work.At("top"), uid, out _);

        Assert.Equal(work.At($"top/.Trash-{uid}"), chosen);
        Assert.True(Directory.Exists(work.At($"top/.Trash-{uid}")));
        Assert.False(Directory.Exists(work.At($"elsewhere/{uid}")));
    }

    [Theory]
    [InlineData(".Trash-{0}", "755", "700", true)]
    [InlineData(".Trash-{0}", "755", "777", false)]
    [InlineData(".Trash-{0}", "755", "770", false)]
    [InlineData(".Trash-{0}", "2775", "2775", true)]
    [InlineData(".Trash-{0}", "775", "777", false)]
    [InlineData(".Trash-{0}", "777", "777", true)]
    [InlineData(".Trash-{0}", "1777", "770", false)]
    [InlineData(".Trash/{0}", "777", "777", false)]
    [InlineData(".Trash/{0}", "777", "755", true)]
    public void TopdirTrash_UsesAnExistingFolderOnlyWhenItIsNoMoreOpenThanItsParent(string folder, string topMode, string mode, bool used)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        uint uid = LinuxNative.GetEffectiveUserId();
        string trash = work.At("top/" + string.Format(CultureInfo.InvariantCulture, folder, uid));
        Directory.CreateDirectory(trash);
        File.SetUnixFileMode(work.At("top"), (UnixFileMode)Convert.ToInt32(topMode, 8));
        if (folder.StartsWith(".Trash/", StringComparison.Ordinal))
        {
            File.SetUnixFileMode(work.At("top/.Trash"), (UnixFileMode)Convert.ToInt32("1777", 8));
        }

        File.SetUnixFileMode(trash, (UnixFileMode)Convert.ToInt32(mode, 8));

        Assert.Equal(used ? trash : null, TrashBin.TopdirTrash(work.At("top"), uid, out string reason));
        if (!used) Assert.Equal($"other users can write to its Trash folder '{trash}'", reason);
    }

    [Fact]
    public void IsNoMoreOpen_AllowsTheGroupOnlyWhenItIsTheParentsGroup()
    {
        if (OperatingSystem.IsWindows()) return;

        UnixOwnership.FileOwnership Of(uint group) => new(1000, group, UnixFileMode.UserWrite | UnixFileMode.GroupWrite);
        Assert.True(TrashBin.IsNoMoreOpen(Of(5), Of(5)));
        Assert.False(TrashBin.IsNoMoreOpen(Of(6), Of(5)));
        Assert.False(TrashBin.IsNoMoreOpen(Of(5), default));
    }

    [Fact]
    public void TopdirTrash_DoesNotUseAFolderOfAnotherUser()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        uint other = LinuxNative.GetEffectiveUserId() + 1;
        Directory.CreateDirectory(work.At($"top/.Trash-{other}"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Assert.Null(TrashBin.TopdirTrash(work.At("top"), other, out string reason));
        Assert.Equal($"its Trash folder '{work.At($"top/.Trash-{other}")}' belongs to another user", reason);
    }

    [Fact]
    public void IsOwnTrashFolder_AcceptsTheOwnerThatRootGivesNewItems()
    {
        if (OperatingSystem.IsWindows()) return;

        Assert.True(TrashBin.IsOwnTrashFolder(owner: 1000, uid: 0, newItemUid: 1000));
        Assert.False(TrashBin.IsOwnTrashFolder(owner: 1001, uid: 0, newItemUid: 1000));
        Assert.False(TrashBin.IsOwnTrashFolder(owner: 1000, uid: 0, newItemUid: null));
    }

    [Fact]
    public void TrashAsRoot_GivesTheTrashFoldersAndInfoFileTheirOwner()
    {
        if (!OperatingSystem.IsLinux() || LinuxMetadata.OtherGroup() is not uint group) return;

        using var work = new Work();
        Files.Write(work.At("src/f"), "f");
        Directory.CreateDirectory(work.At("top"));
        UnixOwnership.NewItemOwnerOverride.Value = (LinuxNative.GetEffectiveUserId(), group);
        try
        {
            WithHomeTrash(work, home =>
            {
                Assert.Empty(Job.Trash([work.At("src/f")]).Errors);

                foreach (string made in new[] { home, Path.Join(home, "files"), Path.Join(home, "info"), Path.Join(home, "info/f.trashinfo") })
                {
                    Assert.Equal(group, LinuxMetadata.Gid(made));
                }
            });

            string topdir = TrashBin.TopdirTrash(work.At("top"), LinuxNative.GetEffectiveUserId(), out _)!;
            Assert.Equal(group, LinuxMetadata.Gid(topdir));
        }
        finally
        {
            UnixOwnership.NewItemOwnerOverride.Value = null;
        }
    }

    [Theory]
    [InlineData("n", 251)]
    [InlineData("é", 125)]
    public void TrashFileWithTheLongestName_ShortensTheTrashName_AndKeepsThePath(string letter, int count)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var work = new Work();
        string name = string.Concat(Enumerable.Repeat(letter, count)) + ".txt";
        string source = work.At("src/" + name);
        Files.Write(source, "text");

        WithHomeTrash(work, home =>
        {
            FileJobResult result = Job.Trash([source]);

            Assert.Empty(result.Errors);
            Assert.Equal(1, result.Done);
            string trashed = Path.GetFileName(Directory.GetFiles(Path.Join(home, "files")).Single());
            Assert.EndsWith(".txt", trashed);
            string info = Files.Read(Path.Join(home, "info", trashed + ".trashinfo"));
            Assert.Contains(TrashBin.InfoText(source, DateTime.Now).Split('\n')[1] + "\n", info);
        });
    }

    [Fact]
    public void TrashWithADestination_IsRejected()
    {
        using var work = new Work();
        var host = new ScriptedHost();
        var progress = new FileJobProgress();

        Assert.Throws<ArgumentException>(() => FileJob.Run(new FileJobRequest(FileJobKind.Trash, [work.Root], work.Root), host, progress, default));
    }
}
