namespace Csvedit.Tests;

/// <summary>
/// The command line, through <see cref="Program.Run"/> with writers for stdout and stderr.
/// </summary>
public sealed class ProgramTests
{
    private const string Usage =
        "usage: csvedit <file>\n" +
        "       csvedit               pick a recently used file\n" +
        "       csvedit --version\n";

    private const string NotImplemented = "csvedit: not implemented yet\n";

    [Fact]
    public void Version_prints_the_informational_version()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(["--version"], stdout, stderr);

        Assert.Equal(0, code);
        Assert.StartsWith("csvedit ", stdout.ToString());
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("data.csv", "extra.csv")]
    [InlineData("--version", "data.csv")]
    public void Usage_errors_print_usage_to_stderr_and_return_2(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(args, stdout, stderr);

        Assert.Equal(2, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(Usage, stderr.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void No_arguments_are_not_implemented_yet()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run([], stdout, stderr);

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(NotImplemented, stderr.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void A_file_argument_is_not_implemented_yet()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = Program.Run(["data.csv"], stdout, stderr);

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Equal(NotImplemented, stderr.ToString().Replace("\r\n", "\n"));
    }
}
