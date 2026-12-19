using Cleanup.Core.Config;
using Cleanup.Tui;
using Shared.Tui;

namespace Cleanup.Tests;

/// <summary>What the cleanup factory matches, and how it opens a configuration, a missing one and a broken one.</summary>
[Collection("Terminal GUI")]
public sealed class CleanupEditorFactoryTests : IDisposable
{
    private readonly CleanupSessionFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void It_is_named_cleanup_and_matches_a_config_by_its_schema_and_not_another_json_file_or_a_missing_one()
    {
        string config = _fixture.ConfigPath;
        File.WriteAllText(config, CleanupSessionFixture.ConfigSelecting(selected: true));
        string other = Path.Combine(_fixture.World.Root, "other.json");
        File.WriteAllText(other, "{ \"$schema\": \"https://example.test/other.schema.json\" }");

        Assert.Equal("cleanup", _fixture.Factory.Id);
        Assert.Equal("Clean up disk", _fixture.Factory.Name);
        Assert.True(_fixture.Factory.Matches(config));
        Assert.False(_fixture.Factory.Matches(other));
        Assert.False(_fixture.Factory.Matches(Path.Combine(_fixture.World.Root, "missing.json")));
    }

    [Fact]
    public void A_missing_file_is_an_error_with_FileCreation_None()
    {
        IOException error = Assert.Throws<IOException>(() => _fixture.Factory.Open(_fixture.Host, _fixture.ConfigPath, FileCreation.None));

        Assert.Equal(_fixture.ConfigPath + " does not exist.", error.Message);
    }

    [Fact]
    public void A_missing_file_with_a_creation_opens_with_the_defaults_and_writes_nothing()
    {
        var session = (CleanupSession)_fixture.Factory.Open(_fixture.Host, _fixture.ConfigPath, FileCreation.Ask)!;

        Assert.False(File.Exists(_fixture.ConfigPath));
        Assert.Equal(_fixture.ConfigPath, session.Path);
        Assert.Empty(session.Settings.Categories);
        Assert.Empty(_fixture.Asked);
        session.Dispose();
    }

    [Fact]
    public void A_config_that_does_not_load_throws_its_message_and_opens_nothing()
    {
        File.WriteAllText(_fixture.ConfigPath, "{ \"$schema\": \"" + CleanupConfig.SchemaUri + "\", \"version\": 99 }");

        IOException error = Assert.Throws<IOException>(() => _fixture.Factory.Open(_fixture.Host, _fixture.ConfigPath, FileCreation.None));

        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public void A_config_that_loads_opens_a_tab_that_shows_its_path_and_starts_no_check()
    {
        File.WriteAllText(_fixture.ConfigPath, CleanupSessionFixture.ConfigSelecting(selected: false));

        var session = (CleanupSession)_fixture.Factory.Open(_fixture.Host, _fixture.ConfigPath, FileCreation.None)!;

        Assert.Equal(Path.GetFullPath(_fixture.ConfigPath), session.Path);
        Assert.IsType<ReadyState>(session.State);
        Assert.Null(session.Model.CheckedAtUtc);
        session.Dispose();
    }
}
