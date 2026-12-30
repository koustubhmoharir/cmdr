using Cleanup.Core.Config;
using Cleanup.Tui;

namespace Cleanup.Tests;

/// <summary>Which files are refused as a configuration, and how the tab of a configuration, a missing one and a broken one is made.</summary>
[Collection("Terminal GUI")]
public sealed class CleanupSessionsTests : IDisposable
{
    private readonly CleanupSessionFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void A_config_is_recognized_by_its_schema_and_another_json_file_and_a_missing_one_are_refused()
    {
        string config = _fixture.ConfigPath;
        File.WriteAllText(config, CleanupSessionFixture.ConfigSelecting(selected: true));
        string other = Path.Combine(_fixture.World.Root, "other.json");
        File.WriteAllText(other, "{ \"$schema\": \"https://example.test/other.schema.json\" }");
        string missing = Path.Combine(_fixture.World.Root, "missing.json");

        Assert.Null(CleanupSessions.Refusal(config));
        Assert.Equal(other + " is not a cleanup config.", CleanupSessions.Refusal(other));
        Assert.Equal(missing + " does not exist.", CleanupSessions.Refusal(missing));
    }

    [Fact]
    public void A_config_that_does_not_load_is_refused_with_its_message()
    {
        File.WriteAllText(_fixture.ConfigPath, "{ \"$schema\": \"" + CleanupConfig.SchemaUri + "\", \"version\": 99 }");

        CleanupConfigException error = Assert.Throws<CleanupConfigException>(() => CleanupConfigLoader.Read(_fixture.ConfigPath));

        Assert.Equal(error.Message, CleanupSessions.Refusal(_fixture.ConfigPath));
    }

    [Fact]
    public void A_missing_file_opens_with_the_defaults_and_writes_nothing()
    {
        CleanupSession session = _fixture.Open();

        Assert.False(File.Exists(_fixture.ConfigPath));
        Assert.Equal(_fixture.ConfigPath, session.Path);
        Assert.Empty(session.Settings.Categories);
        Assert.Empty(_fixture.Asked);
    }

    [Fact]
    public void A_config_that_does_not_load_still_opens_a_tab_and_the_check_shows_its_message()
    {
        File.WriteAllText(_fixture.ConfigPath, "{ \"$schema\": \"" + CleanupConfig.SchemaUri + "\", \"version\": 99 }");

        CleanupSession session = _fixture.Open();
        session.Activate();

        Assert.IsType<MessageState>(session.State);
    }

    [Fact]
    public void A_config_that_loads_opens_a_tab_that_shows_its_path_and_starts_no_check()
    {
        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: false));

        CleanupSession session = _fixture.Open();

        Assert.Equal(Path.GetFullPath(_fixture.ConfigPath), session.Path);
        Assert.IsType<ReadyState>(session.State);
        Assert.Null(session.Model.CheckedAtUtc);
    }
}
