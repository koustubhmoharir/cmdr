using System.Reflection;

namespace Smgr.Tests;

public sealed class ProgramTests
{
    private static (int Code, List<SmgrTab> Shown, string Out, string Error) Run(params string[] args)
    {
        var shown = new List<SmgrTab>();
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = Program.Run(args, stdout, stderr, shown.Add);
        return (code, shown, stdout.ToString(), stderr.ToString());
    }

    [Theory]
    [InlineData("Processes")]
    [InlineData("Processes", "processes")]
    [InlineData("Services", "services")]
    public void The_argument_names_the_tab_that_is_shown(string tab, params string[] args)
    {
        var run = Run(args);
        Assert.Equal(0, run.Code);
        Assert.Equal(Enum.Parse<SmgrTab>(tab), Assert.Single(run.Shown));
        Assert.Equal(string.Empty, run.Out + run.Error);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("--nope")]
    [InlineData("Services")]
    [InlineData("processes", "services")]
    [InlineData("--version", "services")]
    public void Anything_else_is_refused_with_the_usage(params string[] args)
    {
        var run = Run(args);
        Assert.Equal(2, run.Code);
        Assert.Empty(run.Shown);
        Assert.Equal(string.Empty, run.Out);
        Assert.Equal("usage: smgr [processes|services]" + Environment.NewLine + "       smgr --version" + Environment.NewLine, run.Error);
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
