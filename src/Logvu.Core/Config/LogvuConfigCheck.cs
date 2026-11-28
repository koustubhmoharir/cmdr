using Shared.Core;

namespace Logvu.Core.Config;

/// <summary>
/// The configuration check of logvu's configuration documents. It reports the problem logvu would report when it reads the text: the
/// first error the loader finds (the loader stops at the first one), with its pointer. It never runs the file's <c>envScript</c>, and
/// it reads nothing but the text it is given.
/// </summary>
public sealed class LogvuConfigCheck : IConfigCheck
{
    /// <summary>Gets the $id of logvu's configuration schema (<see cref="LogvuConfig.SchemaUri"/>).</summary>
    public string SchemaId => LogvuConfig.SchemaUri;

    /// <summary>Gets the name shown with the problems: <c>logvu</c>.</summary>
    public string Name => "logvu";

    /// <summary>
    /// Checks the text of the configuration file at <paramref name="path"/>, as <see cref="LogvuConfigFile.Read(string, string)"/> parses
    /// it. A document that cannot be loaded gives one problem, with the pointer the loader reports; a valid document gives none.
    /// </summary>
    /// <param name="path">The path of the file. A relative path is resolved against the current directory, as the loader does.</param>
    /// <param name="text">The file's current text.</param>
    /// <param name="cancellationToken">Cancels the check before it starts; cancellation throws <see cref="OperationCanceledException"/>.</param>
    /// <returns>At most one error. Empty when the configuration is valid.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // The file has no location, so the problem is about the whole document.
            return [new ConfigCheckProblem(ConfigCheckSeverity.Error, $"Invalid configuration path '{path}': {ex.Message}", null)];
        }

        try
        {
            // Read only: the envScript is run by ResolveAsync, which the check never calls.
            LogvuConfigFile.Read(fullPath, text);
            return [];
        }
        catch (LogvuConfigException ex)
        {
            return [new ConfigCheckProblem(ConfigCheckSeverity.Error, ex.Detail, ex.Pointer, ex.OnKey)];
        }
    }
}
