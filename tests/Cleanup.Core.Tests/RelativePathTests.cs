using Cleanup.Core.Config;
using Cleanup.Core.Scan;

namespace Cleanup.Core.Tests;

/// <summary>Paths relative to the configuration file: where they lead, and that they stay in the repository of the file.</summary>
public class RelativePathTests
{
    private static CleanupSettings Read(string folder, string member) =>
        CleanupConfigLoader.Read(Path.Combine(folder, "cleanup.json"), "{ " + member + " }");

    private static string Only(CleanupSettings settings) => Assert.Single(settings.Allowed).On(PlatformKind.Linux, "/home/x")!;

    [Theory]
    [InlineData("out", "projects/repo/tools/out")]
    [InlineData("./out/", "projects/repo/tools/out")]
    [InlineData(".", "projects/repo/tools")]
    [InlineData("..", "projects/repo")]
    [InlineData("../other/x", "projects/repo/other/x")]
    public void A_relative_path_starts_from_the_folder_of_the_file(string path, string expected)
    {
        using var world = new CleanupWorld();
        world.Make("projects/repo/.git");
        string folder = world.Make("projects/repo/tools");

        Assert.Equal(Path.Combine(world.Root, expected), Only(Read(folder, $"\"allowed\": [\"{path}\"]")));
    }

    [Theory]
    [InlineData("\"allowed\": [\"ok\", \"../..\"]", "/allowed/1")]
    [InlineData("\"allowed\": [\"../../repo2\"]", "/allowed/0")]
    [InlineData("\"excluded\": [\"../../other\"]", "/excluded/0")]
    [InlineData("\"categories\": { \"testOutput\": { \"folders\": [\"../../*/x\"] } }", "/categories/testOutput/folders/0")]
    public void A_relative_path_that_leaves_the_repository_is_refused_with_its_pointer(string member, string pointer)
    {
        using var world = new CleanupWorld();
        world.Make("projects/repo/.git");
        world.Make("projects/repo2");
        string folder = world.Make("projects/repo/tools");

        CleanupConfigException error = Assert.Throws<CleanupConfigException>(() => Read(folder, member));

        Assert.Equal(pointer, error.Pointer);
        Assert.Contains("leads out of the repository " + Path.Combine(world.Projects, "repo"), error.Detail);
    }

    [Fact]
    public void A_link_in_the_repository_that_leads_out_of_it_is_refused()
    {
        using var world = new CleanupWorld();
        string repo = world.Make("projects/repo");
        world.Make("projects/repo/.git");
        Directory.CreateSymbolicLink(Path.Combine(repo, "away"), world.Make("outside"));

        Assert.Throws<CleanupConfigException>(() => Read(repo, "\"allowed\": [\"away/x\"]"));
    }

    [Fact]
    public void A_link_that_a_wildcard_finds_is_left_out_when_it_leads_out_of_the_repository()
    {
        using var world = new CleanupWorld();
        string repo = world.Make("projects/repo");
        world.Make("projects/repo/.git");
        string inside = world.Make("projects/repo/a/bin");
        world.Make("projects/repo/b");
        Directory.CreateSymbolicLink(Path.Combine(repo, "b", "bin"), world.Make("outside/bin"));
        CleanupSettings settings = Read(repo, "\"allowed\": [\".\"], \"categories\": { \"dotnetBuildOutput\": { \"folders\": [\"*/bin\"] } }");

        Assert.Equal([inside], world.Scan(settings, "dotnetBuildOutput").Folders);
    }

    [Fact]
    public void Without_a_repository_a_relative_path_may_go_up_but_not_to_the_root()
    {
        // The temporary folder of the test is in no repository, unless another program has just made one there.
        using var world = new CleanupWorld();
        if (ConfigFolder.Of(Path.Combine(world.Root, "cleanup.json")).Repository is not null)
        {
            return;
        }

        string folder = world.Make("projects/tools");

        Assert.Equal(Path.Combine(world.Root, "artifacts"), Only(Read(folder, "\"allowed\": [\"../../artifacts\"]")));
        Assert.Throws<CleanupConfigException>(() => Read("/x", "\"allowed\": [\"..\"]"));
    }

    [Fact]
    public void A_nested_repository_is_the_limit_and_an_absolute_path_has_none()
    {
        using var world = new CleanupWorld();
        world.Make("projects/repo/.git");
        world.File("projects/repo/sub/.git"); // a submodule has a file
        string sub = Path.Combine(world.Projects, "repo", "sub");

        Assert.Throws<CleanupConfigException>(() => Read(sub, "\"allowed\": [\"..\"]"));
        Assert.Equal(world.Projects, Only(Read(sub, $"\"allowed\": [\"{world.Projects}\"]")));
        Assert.Equal("/home/x/other", Only(Read(sub, "\"allowed\": [\"~/other\"]")));
    }

    [Fact]
    public void A_file_reached_through_a_link_counts_where_it_really_is()
    {
        using var world = new CleanupWorld();
        world.Make("projects/repo/.git");
        string real = world.File("projects/repo/cleanup.json");
        File.WriteAllText(real, "{ \"allowed\": [\"../x\"] }");
        string link = Path.Combine(world.Home, "cleanup.json");
        File.CreateSymbolicLink(link, real);

        Assert.Throws<CleanupConfigException>(() => CleanupConfigLoader.Read(link));
        File.WriteAllText(real, "{ \"allowed\": [\"x\"] }");
        Assert.Equal(Path.Combine(world.Projects, "repo", "x"), Only(CleanupConfigLoader.Read(link)));
    }
}
