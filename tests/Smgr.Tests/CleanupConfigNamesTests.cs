namespace Smgr.Tests;

public sealed class CleanupConfigNamesTests
{
    private static string Full(string path) => System.IO.Path.GetFullPath(path);

    private static string[] Names(params string[] paths)
    {
        string[] full = paths.Select(Full).ToArray();
        var names = CleanupConfigNames.Of(full);
        return full.Select(path => names[path]).ToArray();
    }

    [Fact]
    public void A_config_is_its_folder_and_file_with_more_folders_where_two_look_the_same()
    {
        Assert.Equal(["devcontainer/cleanup.json", "other/cleanup.json"], Names("/a/devcontainer/cleanup.json", "/a/other/cleanup.json"));
        Assert.Equal(["x/dev/c.json", "y/dev/c.json", "b/c.json"], Names("/a/x/dev/c.json", "/a/y/dev/c.json", "/a/b/c.json"));
    }

    [Theory]
    [InlineData("devcontainer/cleanup.json", "devcontainer")]
    [InlineData("devcontainer/other.json", "devcontainer/other.json")]
    [InlineData("/cleanup.json", "/cleanup.json")]
    public void The_short_name_of_the_usual_file_is_its_folder(string name, string expected) => Assert.Equal(expected, CleanupConfigNames.Short(name));

    [Fact]
    public void A_path_without_more_folders_is_shown_whole()
    {
        if (!OperatingSystem.IsLinux()) return;
        Assert.Equal(["/dev/c.json", "a/dev/c.json"], Names("/dev/c.json", "/a/dev/c.json"));
        Assert.Equal(["/c.json"], Names("/c.json"));
    }
}
