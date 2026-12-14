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
