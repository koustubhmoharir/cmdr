namespace Shared.Core;

/// <summary>
/// A check of a configuration document's text against the rules its application enforces when it loads the document. The
/// check reports problems as data (with JSON pointers to the values they are about) so that an editor can show them where they
/// belong.
/// </summary>
public interface IConfigCheck
{
    /// <summary>
    /// Gets the $id of the schema whose documents this check applies to.
    /// </summary>
    string SchemaId { get; }

    /// <summary>
    /// Gets a short name shown with the problems, such as "cmdr" or "logvu".
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Checks the document's current text. A bad document is described by its problems and never makes this method throw. The
    /// check never runs processes and never touches the network.
    /// </summary>
    /// <param name="path">The path of the document. It resolves relative paths in the document, such as a base file.</param>
    /// <param name="text">The document's current text.</param>
    /// <param name="cancellationToken">A token that cancels the check.</param>
    /// <returns>The problems found, in the order the application would report them. Empty when the document has none.</returns>
    IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken);
}
