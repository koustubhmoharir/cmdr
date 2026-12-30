using System.Reflection;
using Cleanup.Core.Config;

namespace Smgr.Tests;

public sealed class ProgramTests
{
    private static (int Code, List<string> Shown, string Out, string Error) Run(params string[] args)
    {
        var shown = new List<string>();
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = Program.Run(args, stdout, stderr, (tab, _) =>
        {
            shown.Add(tab.Command);
            return null;
        }, AdminStartTests.Untouched());
        return (code, shown, stdout.ToString(), stderr.ToString());
    }

    [Theory]
    [InlineData("processes")]
    [InlineData("processes", "processes")]
    [InlineData("services", "services")]
    [InlineData("cleanup", "cleanup")]
    public void The_first_operand_names_the_tab_that_is_shown(string tab, params string[] args)
    {
        var run = Run(args);
        Assert.Equal(0, run.Code);
        Assert.Equal(tab, Assert.Single(run.Shown));
        Assert.Equal(string.Empty, run.Out + run.Error);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("Services")]
    [InlineData("--nope")]
    [InlineData("-x")]
    [InlineData("--version", "services")]
    [InlineData("processes", "services")]
    [InlineData("processes", "x")]
    [InlineData("services", "x")]
    [InlineData("cleanup", "a.json", "b.json")]
    [InlineData("cleanup", "-x")]
    [InlineData("processes", "--admin")]
    [InlineData("cleanup", "--admin")]
    [InlineData("--admin", "--admin")]
    [InlineData("--admin", "nope")]
    [InlineData("--admin", "--version")]
    public void An_unknown_tab_and_arguments_a_tab_does_not_take_are_refused_with_the_usage(params string[] args)
    {
        var run = Run(args);
        Assert.Equal(2, run.Code);
        Assert.Empty(run.Shown);
        Assert.Equal(string.Empty, run.Out);
        Assert.Equal(Usage, run.Error);
    }

    private static string Usage => string.Concat(new[]
    {
        "usage: smgr [--admin]", "       smgr [--admin] processes", "       smgr [--admin] services",
        "       smgr [--admin] cleanup [config.json]", "       smgr --version",
    }.Select(line => line + Environment.NewLine));

    [Fact]
    public void The_usage_is_built_from_the_table_of_tabs()
    {
        var expected = new List<string> { "usage: smgr [--admin]" };
        expected.AddRange(FixedTab.All.Select(tab => $"       smgr [--admin] {tab.Command} {tab.Usage}".TrimEnd()));
        expected.Add("       smgr --version");

        Assert.Equal(expected, Run("nope").Error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    // A config that loads, in a new folder.
    private static (string Folder, string Config) NewConfig(string? text)
    {
        string folder = Directory.CreateTempSubdirectory("smgr-program-").FullName;
        string config = Path.Combine(folder, "my.json");
        if (text != null) File.WriteAllText(config, text.Replace("SCHEMA", CleanupConfig.SchemaUri));
        return (folder, config);
    }

    [Fact]
    public void A_config_after_the_cleanup_tab_is_passed_as_a_full_path()
    {
        (string folder, string config) = NewConfig("{ \"$schema\": \"SCHEMA\", \"version\": 1 }");
        try
        {
            var shown = new List<(FixedTab, string?)>();
            string[] args = ["cleanup", Path.GetRelativePath(Directory.GetCurrentDirectory(), config)];

            AdminTarget? Shown(FixedTab tab, string? path)
            {
                shown.Add((tab, path));
                return null;
            }

            Assert.Equal(0, Program.Run(["cleanup"], new StringWriter(), new StringWriter(), Shown, AdminStartTests.Untouched()));
            Assert.Equal(0, Program.Run(args, new StringWriter(), new StringWriter(), Shown, AdminStartTests.Untouched()));

            Assert.Equal([(FixedTab.Cleanup, null), (FixedTab.Cleanup, config)], shown);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void A_config_without_the_tab_name_is_refused_with_the_usage()
    {
        (string folder, string config) = NewConfig("{ \"$schema\": \"SCHEMA\", \"version\": 1 }");
        try
        {
            var run = Run(config);
            Assert.Equal(2, run.Code);
            Assert.Empty(run.Shown);
            Assert.Equal(Usage, run.Error);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData(null, "does not exist.")]
    [InlineData("{ \"$schema\": \"https://example.test/other.schema.json\" }", "is not a cleanup config.")]
    [InlineData("{ \"$schema\": \"SCHEMA\", \"version\": 99 }", "99")]
    public void A_file_that_cannot_be_the_config_is_reported_before_the_interface(string? text, string expected)
    {
        (string folder, string config) = NewConfig(text);
        try
        {
            var run = Run("cleanup", config);

            Assert.Equal(1, run.Code);
            Assert.Empty(run.Shown);
            Assert.Equal(string.Empty, run.Out);
            Assert.StartsWith("smgr: ", run.Error, StringComparison.Ordinal);
            Assert.Contains(expected, run.Error, StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Version_prints_smgr_and_the_informational_version()
    {
        string version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var run = Run("--version");
        Assert.Equal(0, run.Code);
        Assert.Empty(run.Shown);
        Assert.Equal("smgr " + version + Environment.NewLine, run.Out);
        Assert.Equal(string.Empty, run.Error);
    }

    // Requests that an elevated copy refuses, so that nothing is done on any system.
    [Theory]
    [InlineData(ServiceElevation.Flag, "Restart", "invalid/name")]
    [InlineData(ServiceElevation.Flag)]
    [InlineData(ProcessElevation.Flag, "end")]
    [InlineData(ProcessElevation.Flag)]
    public void The_elevation_flags_are_answered_before_the_interface(params string[] args)
    {
        var run = Run(args);
        Assert.NotEqual(0, run.Code);
        Assert.NotEqual(2, run.Code);
        Assert.Empty(run.Shown);
        Assert.Equal(string.Empty, run.Out + run.Error);
    }
}
