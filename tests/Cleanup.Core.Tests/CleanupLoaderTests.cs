using Cleanup.Core.Config;

namespace Cleanup.Core.Tests;

/// <summary>The loader: what it reads, what it refuses, and the JSON pointer of every refusal.</summary>
public class CleanupLoaderTests
{
    private const string Path = "/x/cleanup.json";

    private static CleanupConfigException Refused(string text)
    {
        CleanupConfigException? error = Assert.Throws<CleanupConfigException>(() => CleanupConfigLoader.Read(Path, text));
        return error;
    }

    [Fact]
    public void A_configuration_with_only_comments_and_nothing_else_reads_with_the_defaults()
    {
        CleanupSettings settings = CleanupConfigLoader.Read(Path, "// nothing set\n{ }");

        Assert.Empty(settings.Allowed);
        Assert.Empty(settings.Excluded);
        Assert.Empty(settings.Categories);
    }

    [Fact]
    public void Every_form_of_path_is_read_and_a_path_of_the_other_system_is_valid_but_ignored_here()
    {
        CleanupSettings settings = CleanupConfigLoader.Read(Path, """
            {
              "allowed": ["/srv/projects/", "C:\\work", "D:/data/", "~/keep"],
              "excluded": ["XldrHelper", "~/projects/keep", "/var/keep"],
              "categories": { "testOutput": { "folders": ["/srv/*/bin", "C:\\Projects\\*"] } }
            }
            """);

        Assert.Equal(new[] { "/srv/projects", "C:\\work", "D:\\data", "keep" }, settings.Allowed.Select(p => p.Text).ToArray());
        Assert.Equal("/srv/projects", settings.Allowed[0].On(PlatformKind.Linux, "/home/u"));
        Assert.Null(settings.Allowed[1].On(PlatformKind.Linux, "/home/u"));
        Assert.Equal("C:\\work", settings.Allowed[1].On(PlatformKind.Windows, "C:\\Users\\u"));
        Assert.Equal("/home/u/keep", settings.Allowed[3].On(PlatformKind.Linux, "/home/u"));
        Assert.Equal(3, settings.Excluded.Count);
        Assert.Equal("XldrHelper", settings.Excluded[0].Name);
        Assert.Equal("/srv/*/bin", settings.Categories["testOutput"].Folders![0].Text);
        Assert.Null(settings.Categories["testOutput"].Folders![1].On(PlatformKind.Linux, "/home/u"));
    }

    [Fact]
    public void A_relative_path_is_refused_with_its_pointer()
    {
        CleanupConfigException error = Refused("{ \"allowed\": [\"/ok\", \"relative/path\"] }");

        Assert.Equal("/allowed/1", error.Pointer);
        Assert.False(error.OnKey);
    }

    [Theory]
    [InlineData("/", "/allowed/0")]
    [InlineData("C:\\", "/allowed/0")]
    [InlineData("~/", "/allowed/0")]
    [InlineData("/a//b", "/allowed/0")]
    [InlineData("/a/../b", "/allowed/0")]
    [InlineData("/a/*", "/allowed/0")]
    [InlineData("/a/b?", "/allowed/0")]
    [InlineData("", "/allowed/0")]
    public void Paths_that_are_roots_or_have_empty_or_dot_names_or_wildcards_are_refused(string path, string pointer)
    {
        CleanupConfigException error = Refused($"{{ \"allowed\": [\"{path.Replace("\\", "\\\\")}\"] }}");

        Assert.Equal(pointer, error.Pointer);
    }

    [Fact]
    public void An_excluded_entry_that_is_neither_a_path_nor_a_name_is_refused()
    {
        CleanupConfigException error = Refused("{ \"excluded\": [\"a/b\"] }");

        Assert.Equal("/excluded/0", error.Pointer);
    }

    [Fact]
    public void An_unknown_category_is_refused_at_its_name()
    {
        CleanupConfigException error = Refused("{ \"categories\": { \"noSuchCategory\": { \"enabled\": true } } }");

        Assert.Equal("/categories/noSuchCategory", error.Pointer);
        Assert.True(error.OnKey);
    }

    [Theory]
    [InlineData("2x", "/categories/goBuildTemp/idle")]
    [InlineData("0d", "/categories/goBuildTemp/idle")]
    [InlineData("1000000000d", "/categories/goBuildTemp/idle")]
    [InlineData("14days", "/categories/goBuildTemp/idle")]
    public void A_time_that_is_not_a_whole_number_with_m_h_or_d_is_refused(string idle, string pointer)
    {
        CleanupConfigException error = Refused($"{{ \"categories\": {{ \"goBuildTemp\": {{ \"idle\": \"{idle}\" }} }} }}");

        Assert.Equal(pointer, error.Pointer);
    }

    [Fact]
    public void A_member_that_the_category_does_not_take_is_refused()
    {
        CleanupConfigException idle = Refused("{ \"categories\": { \"dotnetPipes\": { \"idle\": \"1d\" } } }");
        CleanupConfigException largeSize = Refused("{ \"categories\": { \"goBuildTemp\": { \"largeSize\": \"20MB\" } } }");
        CleanupConfigException largeIdle = Refused("{ \"categories\": { \"goBuildTemp\": { \"largeIdle\": \"4h\" } } }");

        Assert.Equal("/categories/dotnetPipes/idle", idle.Pointer);
        Assert.Equal("/categories/goBuildTemp/largeSize", largeSize.Pointer);
        Assert.Equal("/categories/goBuildTemp/largeIdle", largeIdle.Pointer);
    }

    [Fact]
    public void The_go_build_cache_takes_its_large_settings_and_they_are_read_in_bytes()
    {
        CleanupSettings settings = CleanupConfigLoader.Read(Path,
            "{ \"categories\": { \"goBuildCache\": { \"idle\": \"3d\", \"largeIdle\": \"6h\", \"largeSize\": \"2GB\" } } }");

        CategorySettings cache = settings.Categories["goBuildCache"];
        Assert.Equal(TimeSpan.FromDays(3), cache.Idle);
        Assert.Equal(TimeSpan.FromHours(6), cache.LargeIdle);
        Assert.Equal(2L * 1024 * 1024 * 1024, cache.LargeSize);
    }

    [Fact]
    public void A_newer_format_is_refused_at_the_version()
    {
        CleanupConfigException error = Refused("{ \"version\": 2 }");

        Assert.Equal("/version", error.Pointer);
        Assert.Contains("reads formats up to 1", error.Message);
    }

    [Fact]
    public void A_version_below_one_is_refused()
    {
        CleanupConfigException error = Refused("{ \"version\": 0 }");

        Assert.Equal("/version", error.Pointer);
    }

    [Fact]
    public void An_unknown_member_is_refused_rather_than_ignored()
    {
        CleanupConfigException error = Refused("{ \"alowed\": [] }");

        Assert.Contains("alowed", error.Message);
    }

    [Fact]
    public void A_null_category_is_refused_with_its_pointer()
    {
        CleanupConfigException error = Refused("{ \"categories\": { \"goBuildTemp\": null } }");

        Assert.Equal("/categories/goBuildTemp", error.Pointer);
    }

    [Fact]
    public void Malformed_JSON_is_refused_with_its_position()
    {
        CleanupConfigException error = Refused("{ \"allowed\": [ }");

        Assert.Contains("Malformed JSON", error.Message);
    }

    [Fact]
    public void A_folder_with_an_empty_name_between_separators_is_refused()
    {
        CleanupConfigException error = Refused("{ \"categories\": { \"testOutput\": { \"folders\": [\"/a//b\"] } } }");

        Assert.Equal("/categories/testOutput/folders/0", error.Pointer);
    }

    [Fact]
    public void A_question_mark_is_refused_in_a_folder_and_a_star_only_where_a_pattern_is_allowed()
    {
        Assert.Equal("/categories/testOutput/folders/0", Refused("{ \"categories\": { \"testOutput\": { \"folders\": [\"/a?/b\"] } } }").Pointer);
        Assert.Equal("/allowed/0", Refused("{ \"allowed\": [\"/a/*\"] }").Pointer);
    }

    [Fact]
    public void The_settings_of_a_category_that_the_file_leaves_out_stay_absent()
    {
        CleanupSettings settings = CleanupConfigLoader.Read(Path, "{ \"categories\": { \"npmCache\": { \"enabled\": false } } }");

        CategorySettings npm = settings.Categories["npmCache"];
        Assert.False(npm.Enabled);
        Assert.Null(npm.Selected);
        Assert.Null(npm.Folders);
        Assert.Null(npm.Idle);
    }

    [Fact]
    public void The_default_settings_have_no_categories_and_no_places()
    {
        Assert.Empty(CleanupSettings.Default.Categories);
        Assert.Empty(CleanupSettings.Default.Allowed);
        Assert.Empty(CleanupSettings.Default.Excluded);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_a_configuration_error()
    {
        string missing = Path + ".missing";

        Assert.Throws<CleanupConfigException>(() => CleanupConfigLoader.Read(missing));
    }
}
