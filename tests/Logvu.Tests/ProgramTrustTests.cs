using Logvu;
using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;

namespace Logvu.Tests;

/// <summary>
/// The trust question on the command line: a yes stores the folder and runs the script, a no or a closed input runs nothing, a redirected run
/// asks nothing and says how to trust the folder, and a trust that cannot be stored still runs the script once. The main window and the picker
/// are fakes, and the stores are in the test's folder. The scripts run only on Linux, where <c>sh</c> is.
/// </summary>
public sealed class ProgramTrustTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("logvu-program-trust-").FullName;

    private string Config => Path.Combine(_dir, "logvu.json");

    private string Store => Path.Combine(_dir, "trusted.json");

    private string Marker => Path.Combine(_dir, "ran");

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void A_yes_trusts_the_folder_stores_it_runs_the_script_and_opens_the_config()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        var stderr = new StringWriter();
        var opened = new List<LogvuConfig>();

        int code = Run(new StringReader("y\n"), stderr, interactive: true, opened);

        Assert.Equal(0, code);
        Assert.Single(opened);
        Assert.True(File.Exists(Marker));
        Assert.True(new TrustedFolders(Store).IsTrusted(Config));
        Assert.Contains("logvu.json runs a script when it is opened:" + Environment.NewLine, stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains("Trust " + _dir + " and run it? [y/N] ", stderr.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("YES\n")]
    [InlineData("  yes  \n")]
    [InlineData("Y\n")]
    public void A_yes_in_any_case_trusts(string answer)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        var opened = new List<LogvuConfig>();

        int code = Run(new StringReader(answer), new StringWriter(), interactive: true, opened);

        Assert.Equal(0, code);
        Assert.Single(opened);
        Assert.True(new TrustedFolders(Store).IsTrusted(Config));
    }

    [Theory]
    [InlineData("n\n")]
    [InlineData("no\n")]
    [InlineData("\n")]
    [InlineData("")]
    public void A_no_or_an_empty_answer_runs_nothing_and_stores_nothing(string answer)
    {
        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        var stderr = new StringWriter();
        var opened = new List<LogvuConfig>();

        int code = Run(new StringReader(answer), stderr, interactive: true, opened);

        Assert.Equal(1, code);
        Assert.EndsWith("logvu: cancelled" + Environment.NewLine, stderr.ToString(), StringComparison.Ordinal);
        Assert.Empty(opened);
        Assert.False(File.Exists(Marker));
        Assert.False(File.Exists(Store));
    }

    [Fact]
    public void A_redirected_run_does_not_ask_and_says_how_to_trust_the_folder()
    {
        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        var stderr = new StringWriter();
        var opened = new List<LogvuConfig>();

        int code = Run(new ThrowingReader(), stderr, interactive: false, opened);

        Assert.Equal(1, code);
        Assert.Equal(
            $"logvu: {Config} has an envScript and {_dir} is not trusted. Open it in a terminal once to trust the folder." + Environment.NewLine,
            stderr.ToString());
        Assert.Empty(opened);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void A_trusted_folder_runs_without_a_question_even_when_redirected()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        Assert.True(new TrustedFolders(Store).TryTrust(_dir));
        var opened = new List<LogvuConfig>();

        int code = Run(new ThrowingReader(), new StringWriter(), interactive: false, opened);

        Assert.Equal(0, code);
        Assert.Single(opened);
        Assert.True(File.Exists(Marker));
    }

    [Fact]
    public void A_config_without_a_script_is_not_asked_about_even_when_a_person_can_answer()
    {
        File.WriteAllText(Config, "{ \"logsDirectory\": \".\", \"filePrefix\": \"app\", \"fileNamePattern\": \"^app[.]log$\" }");
        var opened = new List<LogvuConfig>();

        int code = Run(new ThrowingReader(), new StringWriter(), interactive: true, opened);

        Assert.Equal(0, code);
        Assert.Single(opened);
        Assert.False(File.Exists(Store));
    }

    [Fact]
    public void A_yes_that_cannot_be_stored_still_runs_the_script_once_and_says_so()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        Directory.CreateDirectory(Store);
        var stderr = new StringWriter();
        var opened = new List<LogvuConfig>();

        int code = Run(new StringReader("y\n"), stderr, interactive: true, opened);

        Assert.Equal(0, code);
        Assert.Contains("logvu: " + LogvuHost.UnsavedTrustMessage + Environment.NewLine, stderr.ToString(), StringComparison.Ordinal);
        Assert.Single(opened);
        Assert.True(File.Exists(Marker));
    }

    // Runs the command line on the config of the test, with the test's stores. The picker is not expected; the main window is recorded.
    private int Run(TextReader input, TextWriter stderr, bool interactive, List<LogvuConfig> opened)
    {
        var io = new CommandIo(input, new StringWriter(), stderr, interactive);
        var stores = new CommandStores(Path.Combine(_dir, "recent.json"), new TrustedFolders(Store));
        return Program.Run(
            [Config],
            io,
            stores,
            (_, _) => throw new InvalidOperationException("The picker is not expected."),
            (config, _, _) => opened.Add(config));
    }

    /// <summary>A reader that fails the test when a question is asked of it.</summary>
    private sealed class ThrowingReader : TextReader
    {
        public override string? ReadLine() => throw new InvalidOperationException("No question was expected.");
    }
}
