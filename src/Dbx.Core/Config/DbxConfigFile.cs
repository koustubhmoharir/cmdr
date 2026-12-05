using Shared.Core;

namespace Dbx.Core.Config;

/// <summary>
/// Finds, reads and validates dbx's configuration file. A missing file is an empty configuration, created on the first save. Every
/// other failure is a <see cref="DbxConfigException"/> that names the file and the problem.
/// </summary>
public static class DbxConfigFile
{
    /// <summary>
    /// The default configuration file: <c>dbx/dbx.json</c> in the application data folder (<c>%APPDATA%</c> on Windows,
    /// <c>$XDG_CONFIG_HOME</c> or <c>~/.config</c> on Linux).
    /// </summary>
    /// <returns>The path, or null when the system has no application data folder.</returns>
    public static string? DefaultPath()
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "dbx", "dbx.json");
    }

    /// <summary>
    /// Reads and validates the file at the path. A missing file, or one in a missing folder, is an empty configuration with the full
    /// path. A file with an error is refused with every error in the exception; warnings go into the configuration.
    /// </summary>
    /// <param name="path">The path of the file; a relative path is resolved against the current directory.</param>
    /// <returns>The configuration.</returns>
    /// <exception cref="DbxConfigException">The path is invalid, the file cannot be read, or it has an error.</exception>
    public static DbxConfig Load(string path)
    {
        string fullPath = FullPath(path);
        if (!File.Exists(fullPath))
        {
            if (Directory.Exists(fullPath))
            {
                throw ReadFailure(fullPath, "it is a folder", null);
            }

            return new DbxConfig(fullPath, null, [], []);
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw ReadFailure(fullPath, ex.Message, ex);
        }

        return Build(fullPath, DbxConfigLoader.Analyze(fullPath, bytes));
    }

    /// <summary>
    /// Parses and validates a text as the file at the path would be read, without touching the disk. Used by tests and by the
    /// configuration check.
    /// </summary>
    /// <param name="path">The path the text is taken for; it names the file in messages and resolves nothing else.</param>
    /// <param name="text">The file's text.</param>
    /// <returns>The configuration.</returns>
    /// <exception cref="DbxConfigException">The path is invalid, or the text has an error.</exception>
    public static DbxConfig Parse(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string fullPath = FullPath(path);
        return Build(fullPath, DbxConfigLoader.AnalyzeText(fullPath, text));
    }

    /// <summary>
    /// The full path of a configuration path. An invalid path is a <see cref="DbxConfigException"/> with one problem and no pointer.
    /// </summary>
    internal static string FullPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            string message = $"Invalid configuration path '{path}': {ex.Message}";
            throw new DbxConfigException(message, message, null, false, [new ConfigCheckProblem(ConfigCheckSeverity.Error, message, null)], ex);
        }
    }

    private static DbxConfig Build(string fullPath, DbxConfigLoader.Analysis analysis)
    {
        return analysis.Config ?? throw Failure(fullPath, analysis.Problems);
    }

    private static DbxConfigException ReadFailure(string fullPath, string reason, Exception? inner)
    {
        string detail = $"could not read the file: {reason}";
        string message = $"Configuration file '{fullPath}': {detail}";
        return new DbxConfigException(message, detail, null, false, [new ConfigCheckProblem(ConfigCheckSeverity.Error, detail, null)], inner);
    }

    /// <summary>
    /// The exception for a file with errors: its message names the file and the first error and says how many more there are; its
    /// problems are all the errors, in file order.
    /// </summary>
    internal static DbxConfigException Failure(string fullPath, IReadOnlyList<ConfigCheckProblem> problems)
    {
        List<ConfigCheckProblem> errors = problems.Where(problem => problem.Severity == ConfigCheckSeverity.Error).ToList();
        ConfigCheckProblem first = errors[0];
        int more = errors.Count - 1;
        string suffix = more == 0 ? string.Empty : more == 1 ? " (and 1 more problem)" : $" (and {more} more problems)";
        string message = $"Configuration file '{fullPath}': {first.Message}{suffix}";
        return new DbxConfigException(message, first.Message, first.Pointer, first.OnKey, errors);
    }
}
