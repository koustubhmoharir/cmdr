using System.Formats.Tar;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

// Inside this namespace the simple name Files would find the namespace Shared.Core.Tests.Files first, so the helper is named here.
using Files = Shared.Core.Tests.Files.Files;

/// <summary>
/// The extract job, end to end: the three layouts for both structures, each rule of the design's table, modes and times. The archives are
/// built here, and the hostile ones are built with the names and kinds that a real archive could hold.
/// </summary>
public class ArchiveExtractTests
{
    private const int OwnerReadWrite = 0x180;
    private const int OwnerAll = 0x1C0;
    private const int PermissionBits = 0x1FF;

    [Fact]
    public void ZipAsIs_KeepsTheTopFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "alpha").File("foo/sub/b.txt", "beta").WriteTo(work.At("in/foo.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Done);
        Assert.Equal(new[] { work.At("out/foo") }, result.Created);
        Assert.Equal("alpha", Files.Read(work.At("out/foo/a.txt")));
        Assert.Equal("beta", Files.Read(work.At("out/foo/sub/b.txt")));
        Assert.True(File.Exists(work.At("in/foo.zip")), "The archive is never changed.");
        Extracts.AssertClean(work);
    }

    [Fact]
    public void ZipContents_PutsWhatIsInTheTopFolderDirectlyInTheTarget()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "alpha").File("foo/sub/b.txt", "beta").WriteTo(work.At("in/foo.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out"), ArchiveLayout.Contents);

        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Done);
        Assert.Equal("alpha", Files.Read(work.At("out/a.txt")));
        Assert.Equal("beta", Files.Read(work.At("out/sub/b.txt")));
        Assert.False(Directory.Exists(work.At("out/foo")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void ZipNewFolder_ReplacesTheTopFolderByTheName()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "alpha").File("foo/sub/b.txt", "beta").WriteTo(work.At("in/foo.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out"), ArchiveLayout.NewFolder, "bar");

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { work.At("out/bar") }, result.Created);
        Assert.Equal("alpha", Files.Read(work.At("out/bar/a.txt")));
        Assert.Equal("beta", Files.Read(work.At("out/bar/sub/b.txt")));
        Assert.False(Directory.Exists(work.At("out/foo")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void ZipNewFolder_WithoutATopFolder_GoesIntoTheNewFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("x.txt", "x").File("y.txt", "y").WriteTo(work.At("in/loose.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/loose.zip"), work.At("out"), ArchiveLayout.NewFolder, "bar");

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { work.At("out/bar") }, result.Created);
        Assert.Equal("x", Files.Read(work.At("out/bar/x.txt")));
        Assert.Equal("y", Files.Read(work.At("out/bar/y.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void ZipAsIs_WithoutATopFolder_LandsInTheTargetAsItIs()
    {
        using var work = new Work();
        new ZipBuilder().File("x.txt", "x").File("y/z.txt", "z").WriteTo(work.At("in/loose.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/loose.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Done);
        Assert.Equal("x", Files.Read(work.At("out/x.txt")));
        Assert.Equal("z", Files.Read(work.At("out/y/z.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void OneFile_IsPlacedInTheTargetWithoutAFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("one.txt", "1").WriteTo(work.At("in/one.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/one.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { work.At("out/one.txt") }, result.Created);
        Assert.Equal("1", Files.Read(work.At("out/one.txt")));
    }

    [Theory]
    [InlineData(ArchiveLayout.AsIs, false, "foo/a.txt")]
    [InlineData(ArchiveLayout.Contents, false, "a.txt")]
    [InlineData(ArchiveLayout.NewFolder, false, "bar/a.txt")]
    [InlineData(ArchiveLayout.AsIs, true, "foo/a.txt")]
    [InlineData(ArchiveLayout.Contents, true, "a.txt")]
    [InlineData(ArchiveLayout.NewFolder, true, "bar/a.txt")]
    public void TarAndTarGz_HaveTheSameLayoutsAsAZip(ArchiveLayout layout, bool gzip, string expected)
    {
        using var work = new Work();
        new TarBuilder().File("foo/a.txt", "alpha").File("foo/sub/b.txt", "beta").WriteTo(work.At("in/foo.tar.gz"), gzip);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/foo.tar.gz"), work.At("out"), layout, "bar");

        Assert.Empty(result.Errors);
        string folder = expected[..^"a.txt".Length];
        Assert.Equal("alpha", Files.Read(work.At("out/" + expected)));
        Assert.Equal("beta", Files.Read(work.At("out/" + folder + "sub/b.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void PlainTarWithoutATopFolder_LandsAsItIs()
    {
        using var work = new Work();
        new TarBuilder().File("x.txt", "x").Dir("y/").File("y/z.txt", "z").WriteTo(work.At("in/loose.tar"), gzip: false);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/loose.tar"), work.At("out"), ArchiveLayout.Contents);

        Assert.Empty(result.Errors);
        Assert.Equal("x", Files.Read(work.At("out/x.txt")));
        Assert.Equal("z", Files.Read(work.At("out/y/z.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void EmptyZip_ExtractsNothingAndIsNotAnError()
    {
        using var work = new Work();
        Files.WriteBytes(work.At("in/empty.zip"), [0x50, 0x4B, 0x05, 0x06, .. new byte[18]]);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/empty.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(0, result.Done);
        Assert.Empty(result.Created);
        Assert.Empty(Files.Names(work.At("out")));
    }

    [Fact]
    public void MissingTarget_WithoutCreateDestination_IsAnError_AndNothingIsCreated()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").WriteTo(work.At("in/foo.zip"));

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out/missing"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.Contains("not an existing folder", result.Errors[0].Message);
        Assert.False(Directory.Exists(work.At("out")));
    }

    [Fact]
    public void CreateDestination_MakesTheTargetAndItsParents()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").WriteTo(work.At("in/foo.zip"));

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out/a/b"), ArchiveLayout.AsIs, createDestination: true);

        Assert.Empty(result.Errors);
        Assert.Equal("a", Files.Read(work.At("out/a/b/foo/a.txt")));
    }

    [Fact]
    public void NewName_IsCheckedLikeAFolderName_AndNothingIsCreated()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").WriteTo(work.At("in/foo.zip"));

        FileJobResult result = Extracts.Run(work.At("in/foo.zip"), work.At("out"), ArchiveLayout.NewFolder, "a/b", createDestination: true);

        Assert.Single(result.Errors);
        Assert.False(Directory.Exists(work.At("out")));
    }

    [Fact]
    public void DotDotEntry_IsLeftOut_AndTheRestIsExtracted()
    {
        using var work = new Work();
        new ZipBuilder().File("../evil.txt", "evil").File("ok.txt", "ok").WriteTo(work.At("in/bad.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/bad.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(1, result.Done);
        FileJobError error = Assert.Single(result.Errors);
        Assert.Contains("../evil.txt", error.Message);
        Assert.Equal("ok", Files.Read(work.At("out/ok.txt")));
        Assert.False(File.Exists(work.At("evil.txt")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void AbsoluteName_IsLeftOut()
    {
        using var work = new Work();
        string outside = Path.Join(Path.GetTempPath(), "termex-archive-" + Guid.NewGuid().ToString("N") + ".txt");
        new ZipBuilder().File(outside, "abs").File("ok.txt", "ok").WriteTo(work.At("in/abs.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/abs.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.False(File.Exists(outside));
        Assert.Equal("ok", Files.Read(work.At("out/ok.txt")));
    }

    [Fact]
    public void DotDotInTheMiddle_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("a/../../b.txt", "b").File("ok.txt", "ok").WriteTo(work.At("in/mid.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/mid.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.False(File.Exists(work.At("b.txt")));
        Assert.Equal("ok", Files.Read(work.At("out/ok.txt")));
    }

    [Fact]
    public void NulCharacterInAName_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("bad\0name.txt", "x").File("ok.txt", "ok").WriteTo(work.At("in/nul.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/nul.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.Equal("ok", Files.Read(work.At("out/ok.txt")));
    }

    [Fact]
    public void SymlinkWithAnAbsoluteTarget_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").Link("foo/etc", "/etc").WriteTo(work.At("in/abs-link.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/abs-link.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.Contains("absolute", result.Errors[0].Message);
        Assert.False(Files.Exists(work.At("out/foo/etc")));
    }

    [Fact]
    public void SymlinkLeavingTheTree_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").Link("foo/escape", "../../outside").WriteTo(work.At("in/leave.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/leave.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.Contains("outside the extracted folder", result.Errors[0].Message);
        Assert.False(Files.Exists(work.At("out/foo/escape")));
    }

    [Fact]
    public void SymlinkWithDotDotAfterAPart_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("a/x.txt", "x").Link("l", "a/../../b").WriteTo(work.At("in/dd.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/dd.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.False(Files.Exists(work.At("out/l")));
        Assert.Equal("x", Files.Read(work.At("out/a/x.txt")));
    }

    [Fact]
    public void SymlinkThenAFileThroughIt_RefusesTheFile_AndTheLinkStays()
    {
        using var work = new Work();
        new ZipBuilder().Link("x", "d").File("x/f", "f").WriteTo(work.At("in/through.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/through.zip"), work.At("out"), ArchiveLayout.AsIs);

        FileJobError error = Assert.Single(result.Errors);
        Assert.Contains("x/f", error.Message);
        Assert.True(Files.IsLink(work.At("out/x")));
        Assert.False(File.Exists(work.At("out/x/f")));
        Assert.False(Directory.Exists(work.At("out/d")));
    }

    [Fact]
    public void SymlinkChainWithDotDotAfterAPart_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().Link("a", "b/../c").File("c", "c").WriteTo(work.At("in/chain.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/chain.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.False(Files.Exists(work.At("out/a")));
        Assert.Equal("c", Files.Read(work.At("out/c")));
    }

    [Fact]
    public void SymlinkThatLeavesTheLayoutButNotTheArchive_IsLeftOutOnlyWithContents()
    {
        using var work = new Work();
        new ZipBuilder().File("foo/a.txt", "a").Link("foo/up", "../foo/a.txt").Link("foo/ok", "a.txt").WriteTo(work.At("in/layout.zip"));
        Directory.CreateDirectory(work.At("asis"));
        Directory.CreateDirectory(work.At("contents"));

        FileJobResult asIs = Extracts.Run(work.At("in/layout.zip"), work.At("asis"), ArchiveLayout.AsIs);
        FileJobResult contents = Extracts.Run(work.At("in/layout.zip"), work.At("contents"), ArchiveLayout.Contents);

        Assert.Empty(asIs.Errors);
        Assert.True(Files.IsLink(work.At("asis/foo/up")));
        FileJobError error = Assert.Single(contents.Errors);
        Assert.Contains("outside the extracted folder", error.Message);
        Assert.False(Files.Exists(work.At("contents/up")));
        Assert.True(Files.IsLink(work.At("contents/ok")));
    }

    [Fact]
    public void SymlinkWithNoTarget_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().Link("empty", string.Empty).File("ok.txt", "ok").WriteTo(work.At("in/empty-link.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/empty-link.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.False(Files.Exists(work.At("out/empty")));
        Assert.Equal("ok", Files.Read(work.At("out/ok.txt")));
    }

    [Fact]
    public void HardLinkBeforeItsFile_IsLeftOut()
    {
        using var work = new Work();
        new TarBuilder().Hard("h.txt", "f.txt").File("f.txt", "data").WriteTo(work.At("in/early.tar"), gzip: false);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/early.tar"), work.At("out"), ArchiveLayout.AsIs);

        FileJobError error = Assert.Single(result.Errors);
        Assert.Contains("h.txt", error.Message);
        Assert.False(Files.Exists(work.At("out/h.txt")));
        Assert.Equal("data", Files.Read(work.At("out/f.txt")));
    }

    [Fact]
    public void HardLinkToOutsideTheArchive_IsLeftOut()
    {
        using var work = new Work();
        Files.Write(work.At("secret.txt"), "secret");
        new TarBuilder().Hard("h.txt", "../secret.txt").File("ok.txt", "ok").WriteTo(work.At("in/outside.tar"), gzip: false);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/outside.tar"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.False(Files.Exists(work.At("out/h.txt")));
        Assert.Equal("secret", Files.Read(work.At("secret.txt")));
    }

    [Fact]
    public void HardLink_CopiesTheFileAlreadyUnpacked()
    {
        using var work = new Work();
        new TarBuilder().File("f.txt", "data").Hard("h.txt", "f.txt").WriteTo(work.At("in/copy.tar"), gzip: false);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/copy.tar"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal("data", Files.Read(work.At("out/h.txt")));
        Assert.False(Files.IsLink(work.At("out/h.txt")));
    }

    [Fact]
    public void DuplicatePath_TheLastEntryCounts()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "one").File("a.txt", "two").WriteTo(work.At("in/dup.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/dup.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Done);
        Assert.Equal("two", Files.Read(work.At("out/a.txt")));
    }

    [Fact]
    public void FileThenSymlinkOnTheSamePath_TheLinkCounts()
    {
        using var work = new Work();
        new ZipBuilder().File("a", "one").Link("a", "b").WriteTo(work.At("in/fl.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/fl.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.True(Files.IsLink(work.At("out/a")));
    }

    [Fact]
    public void FileWhereAFolderIsNeeded_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("a", "x").File("a/b", "y").WriteTo(work.At("in/filefolder.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/filefolder.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.Equal("x", Files.Read(work.At("out/a")));
    }

    [Fact]
    public void FolderWhereAFileIsNeeded_IsLeftOut()
    {
        using var work = new Work();
        new ZipBuilder().File("a/b", "y").File("a", "x").WriteTo(work.At("in/folderfile.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/folderfile.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Single(result.Errors);
        Assert.True(Directory.Exists(work.At("out/a")));
        Assert.Equal("y", Files.Read(work.At("out/a/b")));
    }

    [Fact]
    public void NamesThatDifferOnlyInCase_AreLeftOutWhereCaseIsIgnored()
    {
        using var work = new Work();
        new ZipBuilder().File("A.txt", "one").File("a.txt", "two").WriteTo(work.At("in/case.zip"));
        Directory.CreateDirectory(work.At("out"));
        var progress = new FileJobProgress();
        var request = new FileJobRequest(FileJobKind.Extract, [work.At("in/case.zip")], work.At("out")) { Extract = new ExtractOptions(ArchiveLayout.AsIs, null) };

        FileJobResult result = new ArchiveExtractRun(request, new ScriptedHost(), progress, default, caseInsensitive: true).Execute();

        FileJobError error = Assert.Single(result.Errors);
        Assert.Contains("differs only in case", error.Message);
        Assert.Equal(new[] { "A.txt" }, Files.Names(work.At("out")));
    }

    [Fact]
    public void NamesThatDifferOnlyInCase_AreBothKeptWhereCaseMatters()
    {
        using var work = new Work();
        new ZipBuilder().File("A.txt", "one").File("a.txt", "two").WriteTo(work.At("in/case2.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/case2.zip"), work.At("out"), ArchiveLayout.AsIs);

        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            return;
        }

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "A.txt", "a.txt" }, Files.Names(work.At("out")));
    }

    [Fact]
    public void FifoInATar_IsLeftOut_AndTheRestIsExtracted()
    {
        using var work = new Work();
        new TarBuilder().Other(TarEntryType.Fifo, "pipe").File("ok.txt", "ok").WriteTo(work.At("in/fifo.tar"), gzip: false);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/fifo.tar"), work.At("out"), ArchiveLayout.AsIs);

        FileJobError error = Assert.Single(result.Errors);
        Assert.Contains("device or a pipe", error.Message);
        Assert.Equal(new[] { "ok.txt" }, Files.Names(work.At("out")));
    }

    [Fact]
    public void WrongChecksum_StopsTheWholeExtraction_AndPlacesNothing()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/keep.txt"), "keep");
        new ZipBuilder().File("first.txt", "PAYLOAD-ONE").File("second.txt", "second").WriteTo(work.At("in/crc.zip"));
        ArchiveBytes.Replace(work.At("in/crc.zip"), "PAYLOAD-ONE", "PAYLOAD-TWO");

        FileJobResult result = Extracts.Run(work.At("in/crc.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.Contains(result.Errors, error => error.Message.Contains("checksum"));
        Assert.Equal(new[] { "keep.txt" }, Files.Names(work.At("out")));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void MoreDataThanDeclared_StopsTheExtraction()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        new ZipBuilder().File("data.txt", "0123456789").WriteTo(work.At("in/more.zip"));
        ArchiveBytes.PatchCentral32(work.At("in/more.zip"), "data.txt", 24, 4);

        FileJobResult result = Extracts.Run(work.At("in/more.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.Contains(result.Errors, error => error.Message.Contains("more data"));
        Assert.Empty(Files.Names(work.At("out")));
    }

    [Fact]
    public void LessDataThanDeclared_StopsTheExtraction()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        new ZipBuilder().File("data.txt", "0123456789").WriteTo(work.At("in/less.zip"));
        ArchiveBytes.PatchCentral32(work.At("in/less.zip"), "data.txt", 24, 20);

        FileJobResult result = Extracts.Run(work.At("in/less.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.Contains(result.Errors, error => error.Message.Contains("header says"));
        Assert.Empty(Files.Names(work.At("out")));
    }

    [Fact]
    public void PasswordProtectedZip_IsRefused_AndPlacesNothing()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        new ZipBuilder().File("secret.txt", "classified").WriteTo(work.At("in/locked.zip"));
        ArchiveBytes.PatchCentral16(work.At("in/locked.zip"), "secret.txt", 8, 0x0001);

        FileJobResult result = Extracts.Run(work.At("in/locked.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.Contains(result.Errors, error => error.Message.Contains("password"));
        Assert.Empty(Files.Names(work.At("out")));
    }

    [Fact]
    public void TruncatedArchive_IsDamaged_AndPlacesNothing()
    {
        using var work = new Work();
        Directory.CreateDirectory(work.At("out"));
        new ZipBuilder().File("a.txt", "A").WriteTo(work.At("in/cut.zip"));
        byte[] bytes = File.ReadAllBytes(work.At("in/cut.zip"));
        Files.WriteBytes(work.At("in/cut.zip"), bytes[..(bytes.Length / 2)]);

        FileJobResult result = Extracts.Run(work.At("in/cut.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Empty(Files.Names(work.At("out")));
    }

    [Fact]
    public void FileModes_DropSetuid_AndFollowTheUmask()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        new ZipBuilder()
            .File("m/setuid.txt", "s", mode: 0x9ED)
            .File("m/readonly.txt", "r", mode: 0x100)
            .File("m/plain.txt", "p", mode: 0x1A4)
            .WriteTo(work.At("in/modes.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/modes.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        string setuid = work.At("out/m/setuid.txt");
        Assert.Equal(ExpectedFileMode(0x9ED), File.GetUnixFileMode(setuid));
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(setuid) & (UnixFileMode)0xE00);
        Assert.Equal(ExpectedFileMode(0x100), File.GetUnixFileMode(work.At("out/m/readonly.txt")));
        Assert.Equal(ExpectedFileMode(0x1A4), File.GetUnixFileMode(work.At("out/m/plain.txt")));
    }

    [Fact]
    public void Folders_InASetgidTarget_KeepTheInheritedSetgid_ButNotTheArchives()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        new TarBuilder().Dir("m/", (UnixFileMode)0x5ED).Dir("m/sub/").File("m/sub/a.txt", "a").WriteTo(work.At("in/a.tar"), gzip: false);
        foreach (string target in new[] { "shared", "plain" })
        {
            Directory.CreateDirectory(work.At(target));
            if (target == "shared")
            {
                File.SetUnixFileMode(work.At(target), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.SetGroup);
            }

            FileJobResult result = Extracts.Run(work.At("in/a.tar"), work.At(target), ArchiveLayout.AsIs);

            Assert.Empty(result.Errors);
            UnixFileMode expected = target == "shared" ? UnixFileMode.SetGroup : UnixFileMode.None;
            Assert.Equal(expected, File.GetUnixFileMode(work.At(target + "/m")) & (UnixFileMode)0xE00);
            Assert.Equal(expected, File.GetUnixFileMode(work.At(target + "/m/sub")) & (UnixFileMode)0xE00);
        }
    }

    [Fact]
    public void FolderModes_AreAlwaysWritableByTheOwner_AndTheFilesInsideArrive()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        new ZipBuilder().Dir("m/", mode: 0x100).File("m/inside.txt", "i").WriteTo(work.At("in/dirmode.zip"));
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(work.At("in/dirmode.zip"), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(ExpectedFolderMode(0x100), File.GetUnixFileMode(work.At("out/m")));
        Assert.Equal("i", Files.Read(work.At("out/m/inside.txt")));
    }

    [Fact]
    public void ModifiedTimes_AreKept()
    {
        using var work = new Work();
        DateTimeOffset when = new(2021, 3, 4, 10, 0, 0, TimeSpan.Zero);
        // A zip keeps local wall-clock DOS time, and .NET writes its DateTime part without converting, so the zip is given local time.
        DateTimeOffset zipWhen = new(new DateTime(2021, 3, 4, 10, 0, 0, DateTimeKind.Local));
        new ZipBuilder().File("t/z.txt", "z", time: zipWhen).WriteTo(work.At("in/times.zip"));
        new TarBuilder().File("t/t.txt", "t", time: when).WriteTo(work.At("in/times.tar"), gzip: false);
        Directory.CreateDirectory(work.At("out1"));
        Directory.CreateDirectory(work.At("out2"));

        FileJobResult zip = Extracts.Run(work.At("in/times.zip"), work.At("out1"), ArchiveLayout.AsIs);
        FileJobResult tar = Extracts.Run(work.At("in/times.tar"), work.At("out2"), ArchiveLayout.AsIs);

        Assert.Empty(zip.Errors);
        Assert.Empty(tar.Errors);
        Assert.True(Math.Abs((File.GetLastWriteTimeUtc(work.At("out1/t/z.txt")) - zipWhen.UtcDateTime).TotalSeconds) < 2,
            "A zip's time is kept to its 2-second DOS resolution.");
        Assert.Equal(when.UtcDateTime, File.GetLastWriteTimeUtc(work.At("out2/t/t.txt")));
    }

    [Fact]
    public void Progress_CountsItemsAndBytesOfTheUnpacking()
    {
        using var work = new Work();
        new ZipBuilder().File("p/a.txt", new string('a', 10)).File("p/b.txt", new string('b', 20)).WriteTo(work.At("in/progress.zip"));
        Directory.CreateDirectory(work.At("out"));
        var progress = new FileJobProgress();

        FileJobResult result = Extracts.Run(work.At("in/progress.zip"), work.At("out"), ArchiveLayout.AsIs, progress: progress);

        Assert.Empty(result.Errors);
        Assert.Equal(2, progress.ItemsTotal);
        Assert.Equal(2, progress.ItemsDone);
        Assert.Equal(30L, progress.BytesTotal);
        Assert.Equal(30L, progress.BytesDone);
    }

    [Fact]
    public void Result_NamesNoTemporaryFolder()
    {
        using var work = new Work();
        new ZipBuilder().File("a.txt", "one").File("../bad", "x").WriteTo(work.At("in/names.zip"));
        Directory.CreateDirectory(work.At("out"));
        Files.Write(work.At("out/a.txt"), "old");

        FileJobResult result = Extracts.Run(work.At("in/names.zip"), work.At("out"), ArchiveLayout.AsIs, host: new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) });

        Extracts.AssertNoStagingNames(result);
        Assert.Equal("one", Files.Read(work.At("out/a.txt")));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static UnixFileMode ExpectedFileMode(int mode) =>
        (UnixFileMode)(((mode & PermissionBits) | OwnerReadWrite) & (int)Umask.Allowed);

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static UnixFileMode ExpectedFolderMode(int mode) =>
        (UnixFileMode)(((mode & PermissionBits) & (int)Umask.Allowed) | OwnerAll);
}

/// <summary>Runs the extract job with its usual arguments, and the checks that every extract shares.</summary>
internal static class Extracts
{
    public static FileJobResult Run(
        string archive,
        string target,
        ArchiveLayout layout,
        string? newName = null,
        IFileJobHost? host = null,
        FileJobProgress? progress = null,
        CancellationToken token = default,
        bool createDestination = false)
    {
        var request = new FileJobRequest(FileJobKind.Extract, [archive], target)
        {
            Extract = new ExtractOptions(layout, newName),
            CreateDestination = createDestination,
        };
        return FileJob.Run(request, host ?? new ScriptedHost(), progress ?? new FileJobProgress(), token);
    }

    /// <summary>No temporary folder of an extract is left anywhere under the work folder.</summary>
    public static void AssertClean(Work work) =>
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.Root, ".termex-*", SearchOption.AllDirectories));

    /// <summary>No error names the temporary folder, so the user never sees it.</summary>
    public static void AssertNoStagingNames(FileJobResult result)
    {
        foreach (FileJobError error in result.Errors)
        {
            Assert.DoesNotContain(".termex-", error.Path);
            Assert.DoesNotContain(".termex-", error.Message);
        }
    }
}
