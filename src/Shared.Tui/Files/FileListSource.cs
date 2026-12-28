using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The folders that a <see cref="FileListView"/> lists when they are not on the disk, such as the folders of an archive. The list asks the source for
/// a folder's entries, whether a folder exists, and the entries below a folder for a name find. Nothing else is read from the disk, so a source may
/// have paths that do not exist.
/// </summary>
/// <remarks>
/// The entries have full paths below <see cref="Root"/>, and the root is the top of the list: a list with a source never goes above it, and a folder
/// that does not exist is replaced by the nearest one above it that does, up to the root.
/// </remarks>
public abstract class FileListSource
{
    /// <summary>Creates a source whose top folder has the given full path.</summary>
    /// <param name="root">The full path of the top folder. Entries are given with paths below it.</param>
    /// <exception cref="ArgumentException"><paramref name="root"/> is null or empty.</exception>
    protected FileListSource(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        Root = root;
    }

    /// <summary>The full path of the top folder, which the list shows first and does not leave.</summary>
    public string Root { get; }

    /// <summary>
    /// Lists the entries of a folder. The folder is the root or a full path below it. A failure is given as the error of the result, as a listing of
    /// the disk gives it, and the entries read before it are kept.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <param name="cancellation">Stops the reading.</param>
    public abstract FolderContents Read(string folder, CancellationToken cancellation);

    /// <summary>Whether a folder exists in the source. A name that is an entry but not a folder does not exist as one.</summary>
    /// <param name="folder">The full path of the folder.</param>
    public abstract bool Exists(string folder);

    /// <summary>The entries below a folder that a name find may match, as <see cref="FolderSearchOptions.Source"/> takes them.</summary>
    public abstract IFileCandidateSource Search { get; }
}
