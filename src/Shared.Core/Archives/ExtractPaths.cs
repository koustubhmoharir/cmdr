namespace Shared.Core;

/// <summary>
/// Translates between the temporary folder of an extract and the archive. The move that places the unpacked entries works on the temporary
/// folder, but the user must see the archive: a conflict names the archive, and a message does not name the temporary folder.
/// </summary>
internal sealed class ExtractPaths(string staging, string archive)
{
    /// <summary>The temporary folder. Empty when none was made, in which case nothing is translated.</summary>
    internal string Staging { get; } = staging;

    /// <summary>Whether a path is the temporary folder or lies inside it.</summary>
    internal bool IsStaged(string path) => Staging.Length > 0 && FileEntry.IsInside(path, Staging);

    /// <summary>The archive's path for a path in the temporary folder: the folder's own path replaced by the archive's.</summary>
    internal string ToArchive(string path)
    {
        if (!IsStaged(path))
        {
            return path;
        }

        return FileEntry.Same(path, Staging) ? archive : archive + path[Staging.Length..];
    }

    /// <summary>The temporary folder's path for a path that names the archive or lies inside it. The reverse of <see cref="ToArchive"/>.</summary>
    internal string ToStaging(string path)
    {
        if (Staging.Length == 0)
        {
            return path;
        }

        if (FileEntry.Same(path, archive))
        {
            return Staging;
        }

        return FileEntry.IsInside(path, archive) ? Staging + path[archive.Length..] : path;
    }

    /// <summary>A message with the temporary folder's path replaced by the archive's.</summary>
    internal string ToArchiveText(string text) => Staging.Length == 0 ? text : text.Replace(Staging, archive, StringComparison.Ordinal);

    /// <summary>The conflict with its source named as the archive names it.</summary>
    internal FileConflict ToArchive(FileConflict conflict) => conflict with { Source = ToArchive(conflict.Source) };
}
