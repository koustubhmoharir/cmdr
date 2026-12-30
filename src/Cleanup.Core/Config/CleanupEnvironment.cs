namespace Cleanup.Core.Config;

/// <summary>
/// Everything about the run that is not the configuration: the platform, the clock, the environment variables the categories read, the
/// folder the process is in and the file the configuration came from. One record is passed to the scan and to the guard, so that a test
/// gives them a fake of each.
/// </summary>
/// <param name="Platform">The system the cleanup runs on: its home and temporary folders, its processes and its tree walk.</param>
/// <param name="UtcNow">The clock, in UTC. The idle times and the time in the future are measured against it.</param>
/// <param name="GoCacheFolder">The value of the <c>GOCACHE</c> variable, or null when it is not set.</param>
/// <param name="CurrentFolder">The folder the process runs in, which is never deleted.</param>
/// <param name="ConfigPath">The file the configuration was read from, or null without a file. It is never deleted.</param>
public sealed record CleanupEnvironment(
    ICleanupPlatform Platform,
    Func<DateTime> UtcNow,
    string? GoCacheFolder,
    string CurrentFolder,
    string? ConfigPath)
{
    /// <summary>Where the search for a git repository above an item stops; null for the root (see <see cref="Safety.GitState"/>).</summary>
    internal string? GitCeiling { get; init; }

    /// <summary>
    /// That the user agreed to a cleanup with the rights of an administrator (root on Linux). Without it such a run is refused; with it the
    /// items of other users may go too.
    /// </summary>
    public bool AllowElevated { get; init; }

    internal string LocalAppData { get; init; } = Path.Join(Platform.HomeFolder, "AppData", "Local");

    /// <summary>The environment of this process, with a configuration file or without one.</summary>
    public static CleanupEnvironment ForThisSystem(string? configPath) =>
        new(CleanupPlatforms.ForThisSystem(), () => DateTime.UtcNow, GoCache(Environment.GetEnvironmentVariable("GOCACHE")), Environment.CurrentDirectory, configPath)
        {
            LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        };

    /// <summary>
    /// The <c>GOCACHE</c> folder, which becomes a folder that may be emptied, so only a full path of a folder named <c>go-build</c> is taken.
    /// The variable may also be <c>off</c>.
    /// </summary>
    internal static string? GoCache(string? value) =>
        value is not null && Path.IsPathFullyQualified(value) && Path.GetFileName(Path.TrimEndingDirectorySeparator(value)) == "go-build"
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(value))
            : null;
}
