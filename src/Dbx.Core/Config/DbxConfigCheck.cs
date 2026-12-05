using Shared.Core;

namespace Dbx.Core.Config;

/// <summary>
/// The configuration check of dbx's configuration file, used by hosted cfgedit. Unlike the loader, which stops at the errors, it reports
/// every error and every warning, each with its pointer, in file order. It never throws for a bad document, and it reads nothing but
/// the text it is given: it runs no process and contacts no secrets manager.
/// </summary>
public sealed class DbxConfigCheck : IConfigCheck
{
    /// <summary>Gets the $id of dbx's configuration schema (<see cref="DbxConfig.SchemaUri"/>).</summary>
    public string SchemaId => DbxConfig.SchemaUri;

    /// <summary>Gets the name shown with the problems: <c>dbx</c>.</summary>
    public string Name => "dbx";

    /// <summary>
    /// Checks the text of the configuration file at <paramref name="path"/>. A document with errors gives each error and each warning;
    /// a valid document gives its warnings, if any.
    /// </summary>
    /// <param name="path">The path of the file. A relative path is resolved against the current directory, as the loader does.</param>
    /// <param name="text">The file's current text.</param>
    /// <param name="cancellationToken">Cancels the check before it starts; cancellation throws <see cref="OperationCanceledException"/>.</param>
    /// <returns>The problems in file order. Empty when the document has none.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        string fullPath;
        try
        {
            fullPath = DbxConfigFile.FullPath(path);
        }
        catch (DbxConfigException ex)
        {
            // The file has no location, so the problem is about the whole document.
            return ex.Problems;
        }

        return DbxConfigLoader.AnalyzeText(fullPath, text).Problems;
    }
}
