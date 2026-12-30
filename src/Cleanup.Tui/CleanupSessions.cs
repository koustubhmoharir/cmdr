using Cleanup.Core.Config;
using Shared.Core;
using Shared.Tui;

namespace Cleanup.Tui;

/// <summary>Makes the cleanup tab of a configuration file, and says why a file that the user named is not one.</summary>
public static class CleanupSessions
{
    /// <summary>
    /// Why a file cannot be the configuration of a cleanup tab, or null when it can: it must exist, be JSON whose <c>$schema</c> names the
    /// cleanup schema, and load.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    public static string? Refusal(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
        {
            return $"{path} does not exist.";
        }

        if (!JsonSchemaReference.IsConfigFile(path, CleanupConfig.SchemaUri))
        {
            return $"{path} is not a cleanup config.";
        }

        try
        {
            CleanupConfigLoader.Read(path);
            return null;
        }
        catch (Exception ex) when (ex is CleanupConfigException or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Makes the tab of a configuration, for this system: the environment of each check is this system's, and the clock is the system's. A missing
    /// file gives the defaults and writes nothing; the tab's F4 offers to make it. A file that does not load shows its message when the tab checks.
    /// </summary>
    /// <param name="host">The host the tab is in.</param>
    /// <param name="path">The configuration file, which need not exist.</param>
    /// <param name="show">Shows the path of a row, on Enter or a double-click.</param>
    public static CleanupSession Open(IEditorHost host, string path, Action<string> show) =>
        Open(host, path, show, configPath => CleanupEnvironment.ForThisSystem(configPath), () => DateTime.UtcNow);

    /// <param name="host">The host the tab is in.</param>
    /// <param name="path">The configuration file, which need not exist.</param>
    /// <param name="show">Shows the path of a row.</param>
    /// <param name="environmentFor">
    /// Makes the environment of a check, given the configuration file's path or null when there is no file. A check makes a new one, as the process
    /// list of a platform is read once. Tests pass a temporary world.
    /// </param>
    /// <param name="utcNow">The clock of the tab, in UTC. It is the clock of the environments too.</param>
    /// <param name="consent">Whether the user agreed to an elevated cleanup, which the tabs of one host share.</param>
    internal static CleanupSession Open(
        IEditorHost host,
        string path,
        Action<string> show,
        Func<string?, CleanupEnvironment> environmentFor,
        Func<DateTime> utcNow,
        ElevationConsent? consent = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        string full = Path.GetFullPath(path);
        bool exists = File.Exists(full);
        CleanupSettings settings = CleanupSettings.Default;
        if (exists)
        {
            try
            {
                settings = CleanupConfigLoader.Read(full);
            }
            catch (Exception ex) when (ex is CleanupConfigException or IOException or UnauthorizedAccessException)
            {
                // The check reads the file again and shows the message in the tab, where F4 edits the file.
            }
        }

        return new CleanupSession(host, full, settings, exists, show, environmentFor, utcNow, consent);
    }
}
