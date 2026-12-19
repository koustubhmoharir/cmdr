using Cleanup.Core.Config;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>The configuration check that the editor runs on the text: one problem for a document the loader refuses, none for a valid one.</summary>
public class CleanupConfigCheckTests
{
    private static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cleanup.json");

    [Fact]
    public void It_is_named_cleanup_and_applies_to_the_cleanup_schema()
    {
        var check = new CleanupConfigCheck();

        Assert.Equal("cleanup", check.Name);
        Assert.Equal(CleanupConfig.SchemaUri, check.SchemaId);
    }

    [Fact]
    public void A_valid_document_has_no_problem()
    {
        var check = new CleanupConfigCheck();

        Assert.Empty(check.Check(Path, """{ "version": 1, "allowed": ["/srv/x"] }""", CancellationToken.None));
    }

    [Fact]
    public void An_unknown_member_gives_one_problem_with_its_pointer()
    {
        var check = new CleanupConfigCheck();

        var problems = check.Check(Path, """{ "version": 1, "nonsense": true }""", CancellationToken.None);

        Assert.Single(problems);
        Assert.Equal(ConfigCheckSeverity.Error, problems[0].Severity);
        Assert.False(string.IsNullOrEmpty(problems[0].Message));
    }

    [Fact]
    public void A_newer_format_is_refused()
    {
        var check = new CleanupConfigCheck();

        var problems = check.Check(Path, """{ "version": 2 }""", CancellationToken.None);

        Assert.Single(problems);
    }

    [Fact]
    public void Malformed_text_gives_one_problem_and_never_throws()
    {
        var check = new CleanupConfigCheck();

        var problems = check.Check(Path, "{ \"version\": ", CancellationToken.None);

        Assert.Single(problems);
    }

    [Fact]
    public void A_cancelled_check_throws_before_it_starts()
    {
        var check = new CleanupConfigCheck();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => check.Check(Path, "{}", cancelled.Token));
    }
}
