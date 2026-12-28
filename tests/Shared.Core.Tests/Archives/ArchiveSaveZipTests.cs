using System.IO.Compression;
using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>
/// Saving a zip: each kind of change is written and read back, the entries that are kept keep their bytes, the layouts that are not rewritten
/// are read-only, and a change on disk or a cancel leaves the archive as it was.
/// </summary>
public class ArchiveSaveZipTests
{
    private const string Archive = "in/top.zip";

    [Fact]
    public void DeletedFile_IsGoneAfterTheSave()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        Assert.False(document.IsDirty);
        Assert.False(document.CanUndo);
        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(new[] { "top Folder - -", "top/sub Folder - -", "top/sub/b.txt File 4 -", "top/empty Folder - -" }, Trees.Lines(reopened.Listing));
        Assert.Equal(new Dictionary<string, string> { ["top/sub/b.txt"] = "beta" }, Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void DeletedFolder_IsGoneAfterTheSave()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/sub"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Null(reopened.Listing.Find("top/sub"));
        Assert.Null(reopened.Listing.Find("top/sub/b.txt"));
        Assert.Equal(new Dictionary<string, string> { ["top/a.txt"] = "alpha" }, Trees.Texts(reopened.Listing));
        Assert.NotNull(reopened.Listing.Find("top/empty"));
    }

    [Fact]
    public void ReplacedFile_HoldsTheNewContent()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/a.txt"), "replaced");
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/a.txt")], default));

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal("replaced", Trees.Texts(reopened.Listing)["top/a.txt"]);
        Assert.Equal(new[] { "top/a.txt", "top/sub/b.txt" }, Trees.Texts(reopened.Listing).Keys.Order().ToArray());
    }

    [Fact]
    public void AddedTreeLinkAndEmptyFolder_AreWrittenTogether()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("src/tree/deeper"));
        Directory.CreateDirectory(work.At("src"));
        Directory.CreateDirectory(work.At("src/tree/empty"));
        File.WriteAllText(work.At("src/tree/deeper/c.txt"), "gamma");
        File.CreateSymbolicLink(work.At("src/tree/link"), "deeper/c.txt");
        File.WriteAllText(work.At("src/single.txt"), "single");
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        document.Add("top", ArchiveAddition.Read([work.At("src/tree"), work.At("src/single.txt")], default));

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(ArchiveNodeKind.Folder, reopened.Listing.Find("top/empty")!.Kind);
        Assert.Equal(ArchiveNodeKind.Folder, reopened.Listing.Find("top/tree/empty")!.Kind);
        Assert.Equal(ArchiveNodeKind.Link, reopened.Listing.Find("top/tree/link")!.Kind);
        Assert.Equal("deeper/c.txt", reopened.Listing.Find("top/tree/link")!.LinkTarget);
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["top/sub/b.txt"] = "beta",
                ["top/single.txt"] = "single",
                ["top/tree/deeper/c.txt"] = "gamma",
            },
            Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void UndoBeforeTheSave_SavesTheStateThatIsLeft()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        document.Undo();
        document.Delete(["top/sub"]);
        document.Redo();

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(new Dictionary<string, string> { ["top/a.txt"] = "alpha" }, Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void DeletingEverything_LeavesAValidEmptyZip()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Empty(Trees.Lines(reopened.Listing));
        Assert.Equal(0, reopened.Listing.FileCount);
    }

    [Fact]
    public void KeptEntries_AreCopiedByteForByte()
    {
        using var work = new Work();
        var unknown = new byte[] { 0xCD, 0xAB, 0x02, 0x00, 0x01, 0x02 };
        new RawZip()
            .Add("top/keep.txt", "kept with a data descriptor", extra: unknown, comment: "entry comment", descriptor: true)
            .Add("top/drop.txt", "dropped")
            .Add("top/caf\u00e9.txt", "not utf-8", encoding: Encoding.Latin1)
            .WithComment("archive comment")
            .WriteTo(work.At(Archive));
        string before = work.At(Archive);
        string original = work.At("in/original.zip");
        File.Copy(before, original);
        string cafe = ZipNames(before).Single(name => name.StartsWith("top/caf", StringComparison.Ordinal));
        using ArchiveDocument document = ArchiveDocument.Open(before, default);
        document.Delete(["top/drop.txt"]);

        Saves.Now(document);

        Assert.Equal(2, ZipNames(before).Length);
        (byte[] keepLocal, byte[] keepCentral) = Kept(original, "top/keep.txt");
        (byte[] newKeepLocal, byte[] newKeepCentral) = Kept(before, "top/keep.txt");
        Assert.True(keepLocal.SequenceEqual(newKeepLocal), $"keep local: {keepLocal.Length} vs {newKeepLocal.Length}, first difference {FirstDifference(keepLocal, newKeepLocal)}");
        Assert.True(keepCentral.SequenceEqual(newKeepCentral), $"keep central: {keepCentral.Length} vs {newKeepCentral.Length}, first difference {FirstDifference(keepCentral, newKeepCentral)}");
        (byte[] cafeLocal, byte[] cafeCentral) = Kept(original, cafe);
        (byte[] newCafeLocal, byte[] newCafeCentral) = Kept(before, cafe);
        Assert.True(cafeLocal.SequenceEqual(newCafeLocal), $"cafe local: {cafeLocal.Length} vs {newCafeLocal.Length}, first difference {FirstDifference(cafeLocal, newCafeLocal)}");
        Assert.True(cafeCentral.SequenceEqual(newCafeCentral), $"cafe central: {cafeCentral.Length} vs {newCafeCentral.Length}, first difference {FirstDifference(cafeCentral, newCafeCentral)}");
        Assert.Equal("archive comment", Encoding.UTF8.GetString(ZipLayout.Read(before, ZipNames(before)).Comment));
    }

    [Fact]
    public void DuplicateEntries_AreBothDroppedWhenTheirPathIsDeleted()
    {
        using var work = new Work();
        new RawZip().Add("top/dup.txt", "one").Add("top/dup.txt", "two").Add("top/other.txt", "other").WriteTo(work.At(Archive));
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal("two", Trees.Texts(document.Listing)["top/dup.txt"]);

        document.Delete(["top/dup.txt"]);
        Saves.Now(document);

        Assert.Equal(new[] { "top/other.txt" }, ZipNames(work.At(Archive)).Where(name => name != "top/").ToArray());
        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(new Dictionary<string, string> { ["top/other.txt"] = "other" }, Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void Refresh_ReadsTheChangedFileAndKeepsThePendingChanges()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        new RawZip().Add("top/a.txt", "alpha").Add("top/sub/b.txt", "beta").Add("top/c.txt", "gamma").WriteTo(work.At(Archive));

        ArchiveRefresh refresh = document.BeginRefresh();
        using ArchiveRefreshResult result = refresh.Run(default);
        Assert.True(document.Adopt(result));

        Assert.Equal(ArchiveChange.Deleted, document.Listing.Find("top/a.txt")!.Change);
        Assert.Equal(ArchiveNodeKind.File, document.Listing.Find("top/c.txt")!.Kind);
        Assert.True(document.IsDirty);
        Assert.False(document.ChangedOnDisk());
    }

    [Fact]
    public void ZipWithOffsetsAboveTheLimit_IsWrittenWithZip64Offsets()
    {
        using var work = new Work();
        new RawZip().Add("one.txt", "first entry").Add("two.txt", "second entry").WriteTo(work.At("in/limit.zip"));
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/three.txt"), "third entry");
        string[] names = ZipNames(work.At("in/limit.zip"));
        ZipLayout layout = ZipLayout.Read(work.At("in/limit.zip"), names);
        Directory.CreateDirectory(work.At("out"));
        var added = new[] { new ArchiveAddedItem("three.txt", work.At("src/three.txt"), ArchiveNodeKind.File, 11, null, null, null) };

        ZipRewriter.Write(work.At("in/limit.zip"), layout, [true, true], added, work.At("out/limit.zip"), zip32Limit: 20, progress: null, cancellation: default);

        using ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(work.At("out/limit.zip"));
        Assert.Equal(new[] { "one.txt", "two.txt", "three.txt" }, zip.Entries.Select(entry => entry.FullName));
        Assert.Equal("second entry", new StreamReader(zip.GetEntry("two.txt")!.Open()).ReadToEnd());
        Assert.Equal("third entry", new StreamReader(zip.GetEntry("three.txt")!.Open()).ReadToEnd());
        Assert.Equal(0, ExternalTool.Run("unzip", "-t", work.At("out/limit.zip")) ?? 0);
    }

    [Fact]
    public void WithOffset_AboveThe32BitLimit_WritesTheZip64Offset()
    {
        var central = new byte[46 + 5];
        BitConverter.GetBytes(0x02014B50u).CopyTo(central, 0);
        BitConverter.GetBytes((ushort)5).CopyTo(central, 28);
        BitConverter.GetBytes((ushort)0).CopyTo(central, 30);
        BitConverter.GetBytes((ushort)0).CopyTo(central, 32);
        "a.txt"u8.ToArray().CopyTo(central, 46);
        BitConverter.GetBytes(7u).CopyTo(central, 42);

        byte[] moved = ZipRewriter.WithOffset(central, 5_000_000_000, ZipLayout.Max32);

        Assert.Equal(ZipLayout.Max32, BitConverter.ToUInt32(moved, 42));
        Assert.Equal(5_000_000_000L, ZipFields.Zip64Offset(moved));
        Assert.Equal(5, BitConverter.ToUInt16(moved, 28));
    }

    [Fact]
    public void ManyEntries_AreWrittenWithTheZip64End()
    {
        using var work = new Work();
        var builder = new ZipBuilder();
        for (int i = 0; i < 70_000; i++)
        {
            builder.File($"many/f{i:00000}.txt", "x");
        }

        builder.WriteTo(work.At(Archive));
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["many/f00005.txt"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(69_999, reopened.Listing.FileCount);
        Assert.Null(reopened.Listing.Find("many/f00005.txt"));
        Assert.NotNull(reopened.Listing.Find("many/f69999.txt"));
    }

    [Fact]
    public void ModeOfTheArchive_IsKept()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Build(work);
        File.SetUnixFileMode(work.At(Archive), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(work.At(Archive)));
    }

    [Fact]
    public void ArchiveReachedThroughALink_KeepsTheLink()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Build(work);
        string link = work.At("in/link.zip");
        File.CreateSymbolicLink(link, work.At(Archive));
        using ArchiveDocument document = ArchiveDocument.Open(link, default);
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        Assert.NotNull(new FileInfo(link).LinkTarget);
        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Null(reopened.Listing.Find("top/a.txt"));
    }

    [Fact]
    public void PrefixedZip_IsRefusedByTheLayout()
    {
        // A file that starts with junk is not detected as a zip at all, so the layout is checked on the bytes directly.
        using var work = new Work();
        new RawZip().Add("top/one.txt", "one").Add("top/two.txt", "two").WithPrefix(40).WriteTo(work.At(Archive));

        LayoutRefusedException error = Assert.Throws<LayoutRefusedException>(() => ZipLayout.Read(work.At(Archive), ["top/one.txt", "top/two.txt"]));

        Assert.Contains("before its first entry", error.Message);
    }

    [Fact]
    public void OverlappingZip_IsReadOnly()
    {
        using var work = new Work();
        new RawZip().Add("top/one.txt", "one").Add("top/two.txt", "two").WriteTo(work.At(Archive));
        ArchiveBytes.PatchCentral32(work.At(Archive), "top/two.txt", 42, 0);

        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);

        Assert.NotNull(document.ReadOnlyReason);
        Assert.Contains("overlap", document.ReadOnlyReason);
    }

    [Fact]
    public void SplitDirectory_IsRefused()
    {
        using var work = new Work();
        new RawZip().Add("top/one.txt", "one").WriteTo(work.At("in/split.zip"));
        var bytes = File.ReadAllBytes(work.At("in/split.zip"));
        int end = bytes.Length - 22;
        bytes[end + 4] = 1;
        File.WriteAllBytes(work.At("in/split.zip"), bytes);

        Assert.Throws<LayoutRefusedException>(() => ZipLayout.Read(work.At("in/split.zip"), ["top/one.txt"]));
    }

    [Fact]
    public void ChangeOnDiskBeforeTheSave_IsRefusedAndTheArchiveIsKept()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        File.WriteAllBytes(work.At(Archive), Concat(File.ReadAllBytes(work.At(Archive)), [0x41]));
        byte[] changed = File.ReadAllBytes(work.At(Archive));

        using ArchiveSave save = document.BeginSave();
        Assert.Throws<ArchiveChangedException>(() => save.Run(null, default));

        Assert.Equal(changed, File.ReadAllBytes(work.At(Archive)));
        Assert.True(document.ChangedOnDisk());
    }

    [Fact]
    public void ChangeOnDiskDuringTheSave_IsDetectedBeforeTheReplacement()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        byte[] before = File.ReadAllBytes(work.At(Archive));
        bool touched = false;

        using ArchiveSave save = document.BeginSave();
        Assert.Throws<ArchiveChangedException>(() => save.Run((done, total) =>
        {
            if (!touched)
            {
                touched = true;
                File.WriteAllBytes(work.At(Archive), Concat(before, [0x42]));
            }
        }, default));

        Assert.Equal(Concat(before, [0x42]), File.ReadAllBytes(work.At(Archive)));
    }

    [Fact]
    public void AddedFileVanishedBeforeTheSave_FailsAndNamesIt()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/gone.txt"), "soon gone");
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default, work.At("spill"));
        document.Add("top", ArchiveAddition.Read([work.At("src/gone.txt")], default));
        byte[] before = File.ReadAllBytes(work.At(Archive));
        File.Delete(work.At("src/gone.txt"));

        using ArchiveSave save = document.BeginSave();
        ArchiveException error = Assert.Throws<ArchiveException>(() => save.Run(null, default));

        Assert.Contains("gone.txt", error.Message);
        Assert.Equal(before, File.ReadAllBytes(work.At(Archive)));
        Assert.False(Directory.Exists(work.At("spill")) && Directory.GetFileSystemEntries(work.At("spill")).Length > 0);
    }

    [Fact]
    public void CancelDuringTheWrite_ChangesNothingAndLeavesNoTemporaryFiles()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default, work.At("spill"));
        document.Delete(["top/a.txt"]);
        byte[] before = File.ReadAllBytes(work.At(Archive));
        using var cancel = new CancellationTokenSource();

        using ArchiveSave save = document.BeginSave();
        Assert.Throws<OperationCanceledException>(() => save.Run((done, total) => cancel.Cancel(), cancel.Token));

        Assert.Equal(before, File.ReadAllBytes(work.At(Archive)));
        Assert.Empty(Directory.GetFileSystemEntries(work.At("spill")));
        Assert.True(document.IsDirty);
    }

    [Fact]
    public void UnadoptedResult_IsDisposedWithItsTemporaryFiles()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default, work.At("spill"));
        document.Delete(["top/a.txt"]);
        using ArchiveSave save = document.BeginSave();
        ArchiveSaveResult result = save.Run(null, default);

        result.Dispose();

        Assert.Empty(Directory.GetFileSystemEntries(work.At("spill")));
        Assert.True(document.IsDirty);
    }

    [Fact]
    public void ChangeAfterTheSnapshot_KeepsTheResultFromBeingAdopted()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        using ArchiveSave save = document.BeginSave();
        using ArchiveSaveResult result = save.Run(null, default);
        document.Delete(["top/sub"]);

        Assert.False(document.Adopt(result));
    }

    [Fact]
    public void SavedZip_IsAcceptedByTheSystemTools()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/more.txt"), "more");
        document.Add("top", ArchiveAddition.Read([work.At("src/more.txt")], default));
        Saves.Now(document);

        Assert.Equal(0, ExternalTool.Run("unzip", "-t", work.At(Archive)) ?? 0);
        Assert.Equal(0, ExternalTool.Run("python3", "-I", "-m", "zipfile", "-t", work.At(Archive)) ?? 0);
    }

    [Fact]
    public void SevenZip_IsReadOnlyWithAReason()
    {
        using ArchiveDocument document = ArchiveDocument.Open(Fixture.Of("links.7z"), default);

        Assert.NotNull(document.ReadOnlyReason);
        Assert.Contains("7z", document.ReadOnlyReason);
    }

    [Fact]
    public void FolderWithNoEntryAndNothingLeftInIt_IsWrittenAsAFolder()
    {
        // The archive has no entry for "top", so the folder is implicit. Once its only file is deleted, the tree still shows the folder.
        using var work = new Work();
        new RawZip().Add("top/a.txt", "alpha").Add("keep.txt", "keep").WriteTo(work.At(Archive));
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(ArchiveNodeKind.Folder, reopened.Listing.Find("top")!.Kind);
        Assert.Null(reopened.Listing.Find("top/a.txt"));
    }

    [Fact]
    public void AddedFileEditedAfterTheAdd_IsSavedWithItsNewContent()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/note.txt"), "short");
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/note.txt")], default));
        File.WriteAllText(work.At("src/note.txt"), "a much longer text than before");

        Saves.Now(document);

        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal("a much longer text than before", Trees.Texts(reopened.Listing)["top/note.txt"]);
    }

    [Fact]
    public void ChangedOnDisk_SaveFailsWithTheChangedError()
    {
        using var work = new Work();
        Build(work);
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/a.txt"]);
        new RawZip().Add("top/zz.txt", "zz").WriteTo(work.At(Archive));

        using ArchiveSave save = document.BeginSave();
        ArchiveException error = Assert.ThrowsAny<ArchiveException>(() => save.Run(null, default));

        Assert.IsType<ArchiveChangedException>(error);
    }

    [Fact]
    public void Refresh_DropsAnAddedFileThatTheArchiveNowHasAsAFolder()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("src"));
        File.WriteAllText(work.At("src/fresh"), "a file");
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/fresh")], default));
        new RawZip().Add("top/a.txt", "alpha").Add("top/sub/b.txt", "beta").Add("top/fresh/inner.txt", "inner").WriteTo(work.At(Archive));

        using ArchiveRefreshResult result = document.BeginRefresh().Run(default);
        Assert.True(document.Adopt(result));

        Assert.Equal(new[] { "top/fresh" }, result.LostAdditions.ToArray());
        Assert.False(document.IsDirty);
        Assert.Equal(ArchiveNodeKind.Folder, document.Listing.Find("top/fresh")!.Kind);
        Assert.Equal(ArchiveChange.None, document.Listing.Find("top/fresh")!.Change);
    }

    [Fact]
    public void Refresh_DropsAnAddedFolderThatTheArchiveNowHasAsAFile_AndWhatIsInIt()
    {
        using var work = new Work();
        Build(work);
        Directory.CreateDirectory(work.At("src/dir"));
        File.WriteAllText(work.At("src/dir/x.txt"), "x");
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Add("top", ArchiveAddition.Read([work.At("src/dir")], default));
        new RawZip().Add("top/a.txt", "alpha").Add("top/sub/b.txt", "beta").Add("top/dir", "now a file").WriteTo(work.At(Archive));

        using ArchiveRefreshResult result = document.BeginRefresh().Run(default);
        Assert.True(document.Adopt(result));

        Assert.Equal(new[] { "top/dir", "top/dir/x.txt" }, result.LostAdditions.ToArray());
        Assert.Equal(ArchiveNodeKind.File, document.Listing.Find("top/dir")!.Kind);
        Assert.Null(document.Listing.Find("top/dir/x.txt"));
    }

    [Fact]
    public void Refresh_DropsARemovalThatTheArchiveNoLongerHas()
    {
        using var work = new Work();
        new RawZip().Add("top/a.txt", "alpha").Add("top/b.txt", "beta").WriteTo(work.At(Archive));
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/b.txt"]);
        new RawZip().Add("top/a.txt", "alpha").WriteTo(work.At(Archive));

        using ArchiveRefreshResult result = document.BeginRefresh().Run(default);
        Assert.True(document.Adopt(result));

        Assert.Empty(result.LostAdditions);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void DataDescriptorWithSixtyFourBitSizes_IsKeptWhole()
    {
        // The first entry starts at 0: a 30-byte header, its 9-byte name, 11 bytes of data and a 24-byte descriptor with 64-bit sizes.
        using var work = new Work();
        new RawZip().Add("top/a.txt", "alpha-alpha", descriptor: true, wideDescriptor: true).Add("top/b.txt", "beta").WriteTo(work.At(Archive));
        byte[] original = File.ReadAllBytes(work.At(Archive));
        int firstEntry = 30 + "top/a.txt".Length + "alpha-alpha".Length + 24;
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        document.Delete(["top/b.txt"]);

        Saves.Now(document);

        byte[] saved = File.ReadAllBytes(work.At(Archive));
        Assert.Equal(original[..firstEntry], saved[..firstEntry]);
        using ArchiveDocument reopened = ArchiveDocument.Open(work.At(Archive), default);
        Assert.Equal(new Dictionary<string, string> { ["top/a.txt"] = "alpha-alpha" }, Trees.Texts(reopened.Listing));
    }

    [Fact]
    public void ArchiveOpenedThroughALink_SeesTheTargetRewritten()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // A link's own time is not its target's, so the target's length and time are the ones that must be compared.
        using var work = new Work();
        new RawZip().Add("top/a.txt", "aaaa").WriteTo(work.At("real/target.zip"));
        Directory.CreateDirectory(work.At("in"));
        File.CreateSymbolicLink(work.At(Archive), work.At("real/target.zip"));
        using ArchiveDocument document = ArchiveDocument.Open(work.At(Archive), default);
        Assert.False(document.ChangedOnDisk());

        new RawZip().Add("top/a.txt", "bbbb").WriteTo(work.At("real/target.zip"));
        File.SetLastWriteTimeUtc(work.At("real/target.zip"), DateTime.UtcNow.AddHours(1));

        Assert.True(document.ChangedOnDisk());
    }

    private static void Build(Work work)
    {
        new ZipBuilder()
            .File("top/a.txt", "alpha")
            .File("top/sub/b.txt", "beta")
            .Dir("top/empty/")
            .WriteTo(work.At(Archive));
    }

    private static string[] ZipNames(string path)
    {
        using ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(path);
        return zip.Entries.Select(entry => entry.FullName).ToArray();
    }

    /// <summary>The local bytes of an entry, and its central record with the offset cleared, so that two archives can be compared.</summary>
    private static (byte[] Local, byte[] Central) Kept(string path, string name)
    {
        string[] names = ZipNames(path);
        ZipRecord record = ZipLayout.Read(path, names).Records[Array.IndexOf(names, name)];
        byte[] local = File.ReadAllBytes(path)[(int)record.LocalOffset..(int)record.LocalEnd];
        byte[] central = (byte[])record.Central.Clone();
        Array.Clear(central, 42, 4);
        return (local, central);
    }

    private static byte[] Concat(byte[] first, byte[] second) => [.. first, .. second];

    private static int FirstDifference(byte[] first, byte[] second)
    {
        int length = Math.Min(first.Length, second.Length);
        for (int i = 0; i < length; i++)
        {
            if (first[i] != second[i])
            {
                return i;
            }
        }

        return length;
    }
}
