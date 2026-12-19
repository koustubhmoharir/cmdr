using Cleanup.Core.Scan;

namespace Cleanup.Core.Tests;

/// <summary>The disk a path is on: the longest mount that holds it, from a list of mounts, and the reading of the disks of this system.</summary>
public sealed class DiskSpaceTests
{
    [Fact]
    public void The_mount_of_a_path_is_the_longest_mount_that_holds_it()
    {
        var mounts = new[] { new DiskSpaceInfo("/", 10), new DiskSpaceInfo("/srv/devshare", 20) };

        Assert.Equal("/srv/devshare", DiskSpace.MountOf("/srv/devshare/projects/x", mounts));
        Assert.Equal("/srv/devshare", DiskSpace.MountOf("/srv/devshare", mounts));
        Assert.Equal("/", DiskSpace.MountOf("/home/x", mounts));
    }

    [Fact]
    public void A_path_that_no_mount_holds_has_no_mount_and_an_invalid_path_has_none_either()
    {
        Assert.Null(DiskSpace.MountOf("/x", Array.Empty<DiskSpaceInfo>()));
        Assert.Null(DiskSpace.MountOf("bad\0path", new[] { new DiskSpaceInfo("/", 10) }));
    }

    [Fact]
    public void The_disk_of_the_current_folder_is_the_mount_that_holds_it_and_an_invalid_path_gives_none()
    {
        string folder = Environment.CurrentDirectory;

        DiskSpaceInfo? info = DiskSpace.Of(folder);

        Assert.NotNull(info);
        Assert.Equal(DiskSpace.MountOf(folder, DiskSpace.Mounts()), info.Mount);
        Assert.Null(DiskSpace.Of("bad\0path"));
    }
}
