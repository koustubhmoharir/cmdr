using static Shared.Core.Tests.LinuxMetadata;

namespace Shared.Core.Tests.Config;

/// <summary>Who <see cref="UnixOwnership"/> changes.</summary>
public class UnixOwnershipTests
{
    [Fact]
    public void GiveDirectories_ChangesALinkPutInAFoldersPlace_NotItsTarget()
    {
        if (!OperatingSystem.IsLinux() || OtherGroup() is not uint group) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("victim"));
        uint before = Gid(dir.File("victim"));
        Directory.CreateSymbolicLink(dir.File("new"), dir.File("victim"));

        UnixOwnership.GiveDirectories([dir.File("new")], LinuxNative.GetEffectiveUserId(), group);

        Assert.Equal(before, Gid(dir.File("victim")));
        Assert.Equal(group, Gid(dir.File("new")));
    }
}
