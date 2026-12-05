using System.Reflection;
using Dbx;

namespace Dbx.Tests;

public sealed class ProgramTests
{
    [Fact]
    public void Version_prints_dbx_and_the_informational_version()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        string version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

        int code = Program.Run(["--version"], stdout, stderr);

        Assert.Equal(0, code);
        Assert.Equal("dbx " + version + Environment.NewLine, stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void Unknown_arguments_print_usage_to_stderr_and_return_2()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(["--bogus"], stdout, stderr);

        Assert.Equal(2, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(
            "usage: dbx [config.json]" + Environment.NewLine + "       dbx --version" + Environment.NewLine,
            stderr.ToString());
    }

    [Fact]
    public void No_arguments_report_that_the_user_interface_is_not_implemented_and_return_1()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run([], stdout, stderr);

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal("dbx: the user interface is not implemented yet" + Environment.NewLine, stderr.ToString());
    }
}
