using System.Text.Json;

namespace Logvu.Tests;

/// <summary>
/// Configurations whose <c>envScript</c> runs, for the trust tests. The script touches a marker file, so that a test can see that it ran, and
/// prints an empty object. The scripts run with <c>sh</c>, so the tests that run one are Linux only.
/// </summary>
internal static class TrustFixtures
{
    /// <summary>The <c>envScript</c> object of a script that creates <paramref name="marker"/>.</summary>
    public static string Script(string marker) =>
        JsonSerializer.Serialize(new { program = "sh", args = new[] { "-c", $"touch '{marker}' && echo '{{}}'" } });

    /// <summary>A configuration with that script and a logs directory beside it.</summary>
    public static string Config(string marker) =>
        "{ \"envScript\": " + Script(marker) + ", \"logsDirectory\": \".\", \"filePrefix\": \"app\", \"fileNamePattern\": \"^app[.]log$\" }";
}

/// <summary>An editor host for the tests: it counts the host's keys (Ctrl+Q quits, Ctrl+O browses) and holds the application.</summary>
internal sealed class FakeHost : Shared.Tui.IEditorHost
{
    public FakeHost(Terminal.Gui.App.IApplication app)
    {
        App = app;
    }

    public Terminal.Gui.App.IApplication App { get; }

    public int Quits { get; private set; }

    public int Browses { get; private set; }

    public void Browse() => Browses++;

    public void Quit() => Quits++;

    public void Close(Shared.Tui.IEditorSession session)
    {
    }

    public void Navigate(string path, string? fragment)
    {
    }

    public void History(bool forward)
    {
    }
}
