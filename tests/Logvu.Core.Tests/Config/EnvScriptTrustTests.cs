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
        var trust = new EnvScriptTrust(new TrustedFolders(dir.Full("trusted.json")), question => Record(asked, question, answer: false));

        Assert.Equal(TrustDecision.Run, trust.Permit(file));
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
        var trust = new EnvScriptTrust(store, question => Record(asked, question, answer: false));

        Assert.Equal(TrustDecision.Run, trust.Permit(file));
        Assert.Empty(asked);
    }

    [Fact]
    public void An_untrusted_script_asks_with_the_file_its_command_and_its_folder_and_a_yes_is_saved()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        string store = dir.Full("trusted.json");
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(new TrustedFolders(store), question => Record(asked, question, answer: true));

        Assert.Equal(TrustDecision.Run, trust.Permit(file));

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
        var trust = new EnvScriptTrust(new TrustedFolders(store), question => Record(asked, question, answer: false));

        Assert.Equal(TrustDecision.Declined, trust.Permit(file));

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
        var trust = new EnvScriptTrust(new TrustedFolders(dir.Full("trusted.json")), question => Record(asked, question, answer: true));

        trust.Permit(file);
        Assert.Equal(TrustDecision.Run, trust.Permit(file));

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
        var trust = new EnvScriptTrust(new TrustedFolders(store), question => Record(asked, question, answer: true));

        Assert.Equal(TrustDecision.RunUnsaved, trust.Permit(file));
        Assert.Equal(TrustDecision.RunUnsaved, trust.Permit(file));

        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void Without_a_store_location_every_script_is_asked_about_and_a_yes_is_not_saved()
    {
        using var dir = new ConfigTestDirectory();
        LogvuConfigFile file = Read(dir, Script);
        var asked = new List<TrustQuestion>();
        var trust = new EnvScriptTrust(folders: null, question => Record(asked, question, answer: true));

        Assert.Equal(TrustDecision.RunUnsaved, trust.Permit(file));
        Assert.Equal(TrustDecision.RunUnsaved, trust.Permit(file));

        Assert.Equal(2, asked.Count);
        Assert.False(trust.IsTrusted(file));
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

    private static bool Record(List<TrustQuestion> asked, TrustQuestion question, bool answer)
    {
        asked.Add(question);
        return answer;
    }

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
