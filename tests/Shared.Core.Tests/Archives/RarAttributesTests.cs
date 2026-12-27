using Shared.Core;

namespace Shared.Core.Tests.Archives;

/// <summary>
/// What the attributes of a rar entry say. No fixture holds a link, so the decisions are tested with values: a unix mode is recognised by its
/// type bits, and a rar 5 redirection is a symbolic link or a hard link.
/// </summary>
public class RarAttributesTests
{
    private const uint RegularFile = 0x81A4;      // -rw-r--r--
    private const uint Executable = 0x81ED;       // -rwxr-xr-x
    private const uint Directory = 0x41ED;        // drwxr-xr-x
    private const uint Link = 0xA1FF;             // lrwxrwxrwx
    private const uint WindowsArchive = 0x20;
    private const uint WindowsDirectory = 0x10;
    private const uint WindowsReparsePoint = 0x400;
    private const uint SetGid = 0x400;            // the same bit, inside a unix mode

    [Theory]
    [InlineData(RegularFile, true)]
    [InlineData(Directory, true)]
    [InlineData(Link, true)]
    [InlineData(WindowsArchive, false)]
    [InlineData(WindowsDirectory, false)]
    [InlineData(WindowsReparsePoint, false)]
    public void AUnixModeHasARegularFileFolderOrLinkType(uint attributes, bool unix) =>
        Assert.Equal(unix, RarAttributes.IsUnixMode(attributes));

    [Fact]
    public void TheModeIsThePermissionBits()
    {
        Assert.Equal((UnixFileMode)0x1A4, RarAttributes.Mode(RegularFile));
        Assert.Equal((UnixFileMode)0x1ED, RarAttributes.Mode(Executable));
        Assert.Equal((UnixFileMode)0x1ED, RarAttributes.Mode(Directory));
    }

    [Theory]
    [InlineData(WindowsArchive)]
    [InlineData(WindowsDirectory)]
    [InlineData(0u)]
    public void WindowsAttributesGiveNoMode(uint attributes) =>
        Assert.Null(RarAttributes.Mode(attributes));

    [Fact]
    public void AUnixModeWithNoPermissionsGivesNoMode() =>
        Assert.Null(RarAttributes.Mode(0x8000));

    [Theory]
    [InlineData(RegularFile, "File")]
    [InlineData(Executable, "File")]
    [InlineData(Directory, "Directory")]
    [InlineData(Link, "SymbolicLink")]
    [InlineData(WindowsArchive, "File")]
    public void KindOfAnEntryThatIsNotARedirection(uint attributes, string expected) =>
        Assert.Equal(expected, RarAttributes.KindOf(attributes).ToString());

    [Theory]
    [InlineData(Link, "SymbolicLink")]
    [InlineData(WindowsReparsePoint | WindowsArchive, "SymbolicLink")]
    [InlineData(RegularFile, "HardLink")]
    [InlineData(RegularFile | SetGid, "HardLink")]
    [InlineData(WindowsArchive, "HardLink")]
    [InlineData(0u, "HardLink")]
    public void ARedirectionIsASymbolicLinkOrAHardLink(uint attributes, string expected) =>
        Assert.Equal(expected, RarAttributes.RedirectKind(attributes).ToString());

    [Theory]
    [InlineData(Link, true)]
    [InlineData(RegularFile, false)]
    [InlineData(WindowsReparsePoint, false)]
    public void ALinkModeIsOnlyTheLinkType(uint attributes, bool expected) =>
        Assert.Equal(expected, RarAttributes.IsLinkMode(attributes));
}
