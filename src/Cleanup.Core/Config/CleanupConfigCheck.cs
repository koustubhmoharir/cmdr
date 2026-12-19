using Shared.Core;

namespace Cleanup.Core.Config;

/// <summary>
/// The configuration check of the cleanup's configuration documents. It reports the problem the cleanup would report when it reads the text:
/// the first error the loader finds, with its pointer. It reads the text it is given, and of the disk only which
/// folders are links or repositories, as relative paths need. It never scans anything.
/// </summary>
public sealed class CleanupConfigCheck : IConfigCheck
{
    /// <summary>Gets the $id of the cleanup configuration schema (<see cref="CleanupConfig.SchemaUri"/>).</summary>
    public string SchemaId => CleanupConfig.SchemaUri;

    /// <summary>Gets the name shown with the problems: <c>cleanup</c>.</summary>
    public string Name => "cleanup";

    /// <summary>
    /// Checks the text of the configuration file at <paramref name="path"/>, as <see cref="CleanupConfigLoader.Read(string, string)"/> parses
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

        try
        {
            CleanupConfigLoader.Read(path, text);
            return [];
        }
        catch (CleanupConfigException ex)
        {
            return [new ConfigCheckProblem(ConfigCheckSeverity.Error, ex.Detail, ex.Pointer, ex.OnKey)];
        }
    }
}
