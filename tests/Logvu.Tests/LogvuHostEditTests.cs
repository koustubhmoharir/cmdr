using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;
using Terminal.Gui.App;

namespace Logvu.Tests;

/// <summary>
/// The config the editor's reload loads: a config that does not load and exists has the hint that F4 edits it, and a config that does not exist
/// or loads has none.
/// </summary>
[Collection("Terminal GUI")]
public sealed class LogvuHostEditTests : IDisposable
{
    private readonly LogSet _first = new(1);
    private readonly string _dir = Directory.CreateTempSubdirectory("logvu-host-edit-").FullName;
    private bool _disposed;

    /// <summary>The trust these configs are loaded with: the store is in the test's folder, and no script is trusted or asked about.</summary>
    private EnvScriptTrust Trust => new(new TrustedFolders(Path.Combine(_dir, "trusted.json")), (_, answered) => answered(false));

    [Fact]
    public void A_config_that_does_not_load_and_exists_has_its_message_end_with_the_F4_hint()
    {
        string path = Path.Combine(_dir, "broken.json");
        File.WriteAllText(path, "{ not json");
        using IApplication app = Application.Create();
        app.Init("ansi");

        (LogvuConfig? value, string? error) = TrustFixtures.Settle(done => LogvuHost.LoadConfig(app, null, path, Trust, done));

        Assert.Null(value);
        Assert.StartsWith("Malformed JSON in '", error, StringComparison.Ordinal);
        Assert.EndsWith(" Press F4 to edit it.", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_config_that_does_not_exist_has_no_F4_hint_and_a_config_that_loads_has_no_error()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");

        (LogvuConfig? missingValue, string? missingError) = TrustFixtures.Settle(done => LogvuHost.LoadConfig(app, null, Path.Combine(_dir, "nothing.json"), Trust, done));
        (LogvuConfig? value, string? error) = TrustFixtures.Settle(done => LogvuHost.LoadConfig(app, null, _first.Config.ConfigPath, Trust, done));

        Assert.Null(missingValue);
        Assert.NotNull(missingError);
        Assert.DoesNotContain("Press F4", missingError, StringComparison.Ordinal);
        Assert.NotNull(value);
        Assert.Null(error);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _first.Dispose();
        Directory.Delete(_dir, recursive: true);
    }
}
