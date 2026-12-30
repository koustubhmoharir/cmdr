using Shared.Core;

namespace Shared.Core.Tests.Config;

/// <summary>Who ran sudo, with what sudo recorded given by the test, so that the tests need no root.</summary>
public class FolderUserTests
{
    [Theory]
    [InlineData(true, null)]
    [InlineData(true, 0u)]
    // No account of this system has this id.
    [InlineData(true, 3999999999u)]
    [InlineData(false, 65534u)]
    public void There_is_no_sudo_user_without_root_and_the_id_of_another_account(bool root, uint? sudoUid)
    {
        if (!OperatingSystem.IsLinux()) return;

        Assert.Null(FolderUser.BySudo(root, sudoUid));
    }

    [Fact]
    public void The_sudo_user_has_the_home_folder_of_the_user_database()
    {
        if (!OperatingSystem.IsLinux()) return;
        const uint nobody = 65534;
        string[] entry = File.ReadLines("/etc/passwd").Select(line => line.Split(':')).Single(fields => fields[2] == "65534");

        FolderUser? user = FolderUser.BySudo(root: true, nobody);

        Assert.Equal((nobody, entry[0], entry[5]), (user!.Uid, user.Name, user.Home));
    }
}
