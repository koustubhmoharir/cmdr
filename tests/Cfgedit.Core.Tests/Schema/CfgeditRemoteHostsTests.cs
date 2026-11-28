using System.Text;
using Cfgedit.Core.Schema;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The <c>remoteHosts</c> member of the settings: its reading (names without case, the two decisions, the problems) and its lossless writes
/// (<see cref="CfgeditSettings.SetRemoteHost"/>): the exact text after each, the comments that survive, and no write when nothing changes.
/// The expected texts are written out here, not produced by the code under test.
/// </summary>
public sealed class CfgeditRemoteHostsTests : IDisposable
{
    private const string SchemaId = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"cfgedit-remote-hosts-{Guid.NewGuid():N}");

    public CfgeditRemoteHostsTests()
    {
        Directory.CreateDirectory(_folder);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    private void Write(string text) => File.WriteAllText(SettingsPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private string Read() => File.ReadAllText(SettingsPath);

    [Fact]
    public void A_host_with_a_decision_is_read_with_its_name_compared_without_case()
    {
        Write("{ \"remoteHosts\": { \"WWW.Example.test\": \"deny\", \"cdn.example.test\": \"allow\" } }");

        CfgeditSettings settings = CfgeditSettings.Load(SettingsPath);

        Assert.Null(settings.Problem);
        Assert.Equal(RemoteHostDecision.Deny, settings.RemoteHosts["www.example.TEST"]);
        Assert.Equal(RemoteHostDecision.Allow, settings.RemoteHosts["CDN.example.test"]);
        Assert.False(settings.RemoteHosts.ContainsKey("other.example.test"));
    }

    [Fact]
    public void A_settings_file_with_no_remoteHosts_has_none()
    {
        Write("{}");

        Assert.Empty(CfgeditSettings.Load(SettingsPath).RemoteHosts);
    }

    [Theory]
    [InlineData("{ \"remoteHosts\": { \"example.test\": \"maybe\" } }", "remoteHosts.example.test must be \"allow\" or \"deny\"")]
    [InlineData("{ \"remoteHosts\": { \"example.test\": true } }", "remoteHosts.example.test must be \"allow\" or \"deny\"")]
    [InlineData("{ \"remoteHosts\": [\"example.test\"] }", "remoteHosts must be an object")]
    [InlineData("{ \"remoteHosts\": \"allow\" }", "remoteHosts must be an object")]
    public void A_remoteHosts_that_is_not_an_object_of_allow_and_deny_is_a_problem_and_the_defaults_are_used(string text, string problem)
    {
        Write(text);

        CfgeditSettings settings = CfgeditSettings.Load(SettingsPath);

        Assert.NotNull(settings.Problem);
        Assert.Contains(problem, settings.Problem, StringComparison.Ordinal);
        Assert.Empty(settings.RemoteHosts);
    }

    [Fact]
    public void A_host_is_set_in_a_missing_file_and_the_file_is_created_with_the_schema_reference()
    {
        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost("www.schemastore.org", RemoteHostDecision.Allow);

        Assert.Null(error);
        string expected = "{\n"
            + $"  \"$schema\": \"{SchemaId}\",\n"
            + "  \"remoteHosts\": {\n"
            + "    \"www.schemastore.org\": \"allow\"\n"
            + "  }\n"
            + "}\n";
        Assert.Equal(expected, Read());
        Assert.Equal(RemoteHostDecision.Allow, CfgeditSettings.Load(SettingsPath).RemoteHosts["www.schemastore.org"]);
    }

    [Fact]
    public void Setting_a_host_keeps_the_comments_and_the_other_hosts_and_the_spelling_of_the_host_that_is_there()
    {
        Write(
            "{\n"
            + "  // the hosts I trust\n"
            + "  \"remoteHosts\": {\n"
            + "    \"Example.test\": \"deny\", // old decision\n"
            + "    \"other.test\": \"allow\"\n"
            + "  }\n"
            + "}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost("example.test", RemoteHostDecision.Allow);

        Assert.Null(error);
        string expected = "{\n"
            + "  // the hosts I trust\n"
            + "  \"remoteHosts\": {\n"
            + "    \"Example.test\": \"allow\", // old decision\n"
            + "    \"other.test\": \"allow\"\n"
            + "  }\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void A_new_host_is_added_to_an_existing_remoteHosts_object()
    {
        Write("{\n  \"remoteHosts\": {\n    \"other.test\": \"allow\"\n  }\n}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost("third.test", RemoteHostDecision.Deny);

        Assert.Null(error);
        string expected = "{\n"
            + "  \"remoteHosts\": {\n"
            + "    \"other.test\": \"allow\",\n"
            + "    \"third.test\": \"deny\"\n"
            + "  }\n"
            + "}\n";
        Assert.Equal(expected, Read());
    }

    [Fact]
    public void Removing_a_host_removes_its_entry_and_keeps_the_others()
    {
        Write("{\n  \"remoteHosts\": {\n    \"other.test\": \"allow\",\n    \"third.test\": \"deny\"\n  }\n}\n");

        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost("other.test", null);

        Assert.Null(error);
        Assert.Equal("{\n  \"remoteHosts\": {\n    \"third.test\": \"deny\"\n  }\n}\n", Read());
        Assert.False(CfgeditSettings.Load(SettingsPath).RemoteHosts.ContainsKey("other.test"));
    }

    [Fact]
    public void Removing_a_host_that_is_not_there_writes_nothing()
    {
        string text = "{\n  // untouched\n  \"remoteHosts\": {}\n}\n";
        Write(text);
        DateTime written = File.GetLastWriteTimeUtc(SettingsPath);

        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost("nobody.test", null);

        Assert.Null(error);
        Assert.Equal(text, Read());
        Assert.Equal(written, File.GetLastWriteTimeUtc(SettingsPath));
    }

    [Fact]
    public void Setting_a_host_to_the_decision_it_has_writes_nothing()
    {
        string text = "{\n  \"remoteHosts\": { \"a.test\": \"allow\" }\n}\n";
        Write(text);

        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost("A.test", RemoteHostDecision.Allow);

        Assert.Null(error);
        Assert.Equal(text, Read());
    }

    [Fact]
    public void An_empty_host_name_is_refused_with_a_message_and_nothing_is_written()
    {
        string? error = CfgeditSettings.Load(SettingsPath).SetRemoteHost(string.Empty, RemoteHostDecision.Allow);

        Assert.Equal("the host is empty", error);
        Assert.False(File.Exists(SettingsPath));
    }
}
