using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Logvu.Tests;

/// <summary>
/// The trust question of the pickers, of the reload after F4 and of a hosted session, through <see cref="LogvuHost.TryLoad"/>: a declined
/// question gives no value and no message and shows no dialog; a trusted one runs the script, and the next load does not ask; a trust that
/// cannot be stored runs the script and is reported. The question is a fake, so no dialog is shown. The stores are in the test's folder.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TryLoadTrustTests : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly string _dir = Directory.CreateTempSubdirectory("logvu-tryload-trust-").FullName;
    private readonly IApplication _app;
    private readonly List<TrustQuestion> _asked = [];
    private readonly List<(string Title, string Message)> _notices = [];
    private bool _answer;
    private int _shown;

    public TryLoadTrustTests()
    {
        _app = Application.Create();
        _app.Init("ansi");

        // Ends a run that does not end by itself, so that a failure is reported instead of a hang.
        _app.AddTimeout(Bound, () =>
        {
            _app.RequestStop();
            return false;
        });
    }

    public void Dispose()
    {
        _app.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string Config => Path.Combine(_dir, "logvu.json");

    private string Store => Path.Combine(_dir, "trusted.json");

    private string Marker => Path.Combine(_dir, "ran");

    private EnvScriptTrust Trust => LogvuHost.TrustFor(_app, null, new TrustedFolders(Store), Ask);

    [Fact]
    public void A_declined_question_gives_no_value_and_no_message_shows_no_dialog_and_stores_nothing()
    {
        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        _answer = false;

        (LogvuConfig? value, string? error) = Load();

        Assert.Null(value);
        Assert.Null(error);
        Assert.Single(_asked);
        Assert.Equal(0, _shown);
        Assert.Empty(_notices);
        Assert.False(File.Exists(Store));
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void A_trusted_question_runs_the_script_and_the_next_load_of_the_folder_does_not_ask()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        _answer = true;

        (LogvuConfig? first, string? firstError) = Load();

        Assert.NotNull(first);
        Assert.Null(firstError);
        Assert.True(File.Exists(Marker));
        Assert.Single(_asked);
        Assert.Equal(1, _shown);
        Assert.True(new TrustedFolders(Store).IsTrusted(Config));

        File.Delete(Marker);
        (LogvuConfig? second, string? secondError) = Load();

        Assert.NotNull(second);
        Assert.Null(secondError);
        Assert.True(File.Exists(Marker));
        Assert.Single(_asked);
    }

    [Fact]
    public void A_trust_that_cannot_be_stored_runs_the_script_once_and_is_reported()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        Directory.CreateDirectory(Store);
        _answer = true;

        (LogvuConfig? value, string? error) = Load();

        Assert.NotNull(value);
        Assert.Null(error);
        Assert.True(File.Exists(Marker));
        Assert.Equal([("Trust folder", LogvuHost.UnsavedTrustMessage)], _notices);
    }

    [Fact]
    public void A_config_without_a_script_is_not_asked_about()
    {
        File.WriteAllText(Config, "{ \"logsDirectory\": \".\", \"filePrefix\": \"app\", \"fileNamePattern\": \"^app[.]log$\" }");

        (LogvuConfig? value, string? error) = Load();

        Assert.NotNull(value);
        Assert.Null(error);
        Assert.Empty(_asked);
        Assert.Equal(0, _shown);
    }

    [Fact]
    public void The_reload_after_an_edit_asks_the_same_question_and_a_declined_one_gives_nothing()
    {
        File.WriteAllText(Config, TrustFixtures.Config(Marker));
        _answer = false;

        (LogvuConfig? value, string? error) = TrustFixtures.Settle(done => LogvuHost.LoadConfig(_app, null, Config, Trust, done));

        Assert.Null(value);
        Assert.Null(error);
        Assert.Single(_asked);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void The_question_names_the_file_the_command_and_the_folder_and_cuts_a_long_path_to_fit()
    {
        var question = new TrustQuestion("logvu.json", "sh -c \"" + new string('x', 200) + "\"", "/very/" + new string('d', 200));

        string message = TrustDialog.Message(question);

        string[] lines = message.Split('\n');
        Assert.StartsWith("logvu.json runs a script when it is opened:", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("sh -c \"", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("Trust /very/", lines[3], StringComparison.Ordinal);
        Assert.EndsWith(" and run it?", lines[3], StringComparison.Ordinal);
        Assert.Contains('…', message);
        Assert.All(lines, line => Assert.True(line.Length <= 80, $"the line is {line.Length} characters: {line}"));
    }

    private void Ask(IApplication app, View? from, TrustQuestion question, Action<bool> answered)
    {
        _asked.Add(question);
        answered(_answer);
    }

    private (LogvuConfig? Value, string? Error) Load() =>
        TrustFixtures.Settle(done => LogvuHost.TryLoad(
            _app,
            null,
            Config,
            Trust,
            done,
            onShown: _ => _shown++,
            notify: (title, message, closed) =>
            {
                _notices.Add((title, message));
                closed();
            }));
}
