using System.Text.Json;
using Logvu.Core.Config;
using Logvu.Core.Tests.Config;
using Shared.Core;

namespace Logvu.Core.Tests.Config;

/// <summary>
/// The decision on a configuration's script: what runs without a question, what the answer stores, and what a store that cannot be
/// written does. The trust store is always in the test's own folder.
/// </summary>
public sealed class EnvScriptTrustTests
{
    [Fact]
    public void A_file_without_a_script_runs_and_is_not_asked_about()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, envScript: null);
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(new TrustedFolders(dir.Full("trusted.json")), Asking(asked, answer: false));

        Assert.Equal(TrustDecision.Run, Permit(trust, file));
        Assert.Empty(asked);
    }

    [Fact]
    public void A_script_in_a_trusted_folder_runs_without_a_question()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        var store = new TrustedFolders(dir.Full("trusted.json"));
        Assert.True(store.TryTrust(TrustedFolders.FolderFor(file.ConfigPath)));
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(store, Asking(asked, answer: false));

        Assert.Equal(TrustDecision.Run, Permit(trust, file));
        Assert.Empty(asked);
    }

    [Fact]
    public void An_untrusted_script_asks_with_the_file_its_command_and_its_folder_and_a_yes_is_saved()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        string store = dir.Full("trusted.json");
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(new TrustedFolders(store), Asking(asked, answer: true));

        Assert.Equal(TrustDecision.Run, Permit(trust, file));

        TrustQuestion question = Assert.Single(asked);
        Assert.Equal("logvu.json", question.FileName);
        Assert.Equal("sh -c \"echo x\"", question.Command);
        Assert.Equal(dir.Path, question.Folder);
        Assert.True(trust.IsTrusted(file));
        Assert.True(new TrustedFolders(store).IsTrusted(file.ConfigPath));
    }

    [Fact]
    public void A_no_declines_and_stores_nothing()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        string store = dir.Full("trusted.json");
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(new TrustedFolders(store), Asking(asked, answer: false));

        Assert.Equal(TrustDecision.Declined, Permit(trust, file));

        Assert.Single(asked);
        Assert.False(File.Exists(store));
        Assert.False(trust.IsTrusted(file));
    }

    [Fact]
    public void A_trusted_folder_is_not_asked_about_again()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(new TrustedFolders(dir.Full("trusted.json")), Asking(asked, answer: true));

        Permit(trust, file);
        Assert.Equal(TrustDecision.Run, Permit(trust, file));

        Assert.Single(asked);
    }

    [Fact]
    public void A_yes_that_cannot_be_saved_runs_once_and_the_question_comes_again()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        string store = dir.Full("store-is-a-folder");
        Directory.CreateDirectory(store);
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(new TrustedFolders(store), Asking(asked, answer: true));

        Assert.Equal(TrustDecision.RunUnsaved, Permit(trust, file));
        Assert.Equal(TrustDecision.RunUnsaved, Permit(trust, file));

        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void Without_a_store_location_every_script_is_asked_about_and_a_yes_is_not_saved()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(folders: null, Asking(asked, answer: true));

        Assert.Equal(TrustDecision.RunUnsaved, Permit(trust, file));
        Assert.Equal(TrustDecision.RunUnsaved, Permit(trust, file));

        Assert.Equal(2, asked.Count);
        Assert.False(trust.IsTrusted(file));
    }

    [Fact]
    public void A_question_answered_later_decides_only_when_it_is_answered()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        string store = dir.Full("trusted.json");
        Action<bool>? answer = null;
        var trust = new EnvScriptTrust(new TrustedFolders(store), (_, done) => answer = done);
        var decisions = new List<TrustDecision>();

        trust.Permit(file, decisions.Add);

        Assert.Empty(decisions);
        Assert.NotNull(answer);
        answer!(true);
        Assert.Equal([TrustDecision.Run], decisions);
        Assert.True(new TrustedFolders(store).IsTrusted(file.ConfigPath));
    }

    [Fact]
    public void The_command_quotes_an_argument_with_white_space_or_a_quote()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, "{ \"program\": \"sh\", \"args\": [\"-c\", \"echo \\\"a b\\\"\", \"\"] }");

        Assert.Equal("sh -c \"echo \\\"a b\\\"\" \"\"", file.EnvScriptCommand);
    }

    [Fact]
    public void A_file_without_a_script_has_no_command()
    {
        using var dir = new ConfigTestDirectory();

        Assert.Null(Read(dir, envScript: null).EnvScriptCommand);
    }

    // Permits with an answer that is given at once, and returns the decision the callback received.
    private static TrustDecision Permit(EnvScriptTrust trust, LogvuConfigFile file)
    {
        TrustDecision? decision = null;
        trust.Permit(file, d => decision = d);
        return decision ?? throw new InvalidOperationException("The decision was not given at once.");
    }

    // A question that records each asked question and answers at once.
    private static Action<TrustQuestion, Action<bool>> Asking(List<TrustQuestion> asked, bool answer) =>
        (question, done) =>
        {
            asked.Add(question);
            done(answer);
        };

    private const string Script = "{ \"program\": \"sh\", \"args\": [\"-c\", \"echo x\"] }";

    /// <summary>Reads a configuration in the test's folder, with the given <c>envScript</c> object (or none). The script never runs here.</summary>
    private static LogvuConfigFile Read(ConfigTestDirectory dir, string? envScript)
    {
        string text = "{\n"
            + (envScript is null ? string.Empty : "  \"envScript\": " + envScript + ",\n")
            + "  \"logsDirectory\": \"Logs\",\n  \"filePrefix\": \"SheetKraft\",\n  \"fileNamePattern\": \"^SheetKraft(?:[0-9]+)?[.]log$\"\n}";
        return LogvuConfigFile.Read(dir.Full("logvu.json"), text);
    }
}
