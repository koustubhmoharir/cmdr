namespace Shared.Core;

/// <summary>
/// A file's state as the cheap checks see it: its identity, last write time and length. Two stats are equal when the file has the
/// same identity, write time and length. <see cref="Read"/> takes it; <see cref="Missing"/> is the stat of a file that does not exist.
/// </summary>
/// <param name="Identity">The file's identity, or null when it cannot be read.</param>
/// <param name="LastWriteUtc">The last write time.</param>
/// <param name="Length">The length in bytes, or -1 when the file is missing.</param>
public sealed record FileStat(string? Identity, DateTime LastWriteUtc, long Length)
{
    /// <summary>The stat of a file that is missing, as <see cref="Read"/> reports it.</summary>
    public static FileStat Missing { get; } = new(null, default, -1);

    /// <summary>
    /// Reads the stat of the file at a full path. A missing file has the stat <see cref="Missing"/>.
    /// </summary>
    /// <param name="fullPath">The full path of the file.</param>
    /// <exception cref="TextFileException">
    /// The path is a folder, or the stat cannot be read (access is denied, say). The exception's <see cref="TextFileException.Path"/> is the path.
    /// </exception>
    public static FileStat Read(string fullPath)
    {
        if (Directory.Exists(fullPath))
        {
            throw new TextFileException($"'{fullPath}' is a folder, not a file") { Path = fullPath };
        }

        try
        {
            string physical = PhysicalPath.Resolve(fullPath);
            var info = new FileInfo(physical);
            return new FileStat(FileIdentity.TryGet(physical), info.LastWriteTimeUtc, info.Exists ? info.Length : -1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw ReadFailure(fullPath, ex);
        }
    }

    /// <summary>The exception for a file that cannot be read, with the message for the user.</summary>
    internal static TextFileException ReadFailure(string full, Exception ex)
    {
        return ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => new TextFileException($"the file '{full}' does not exist") { Path = full },
            UnauthorizedAccessException => new TextFileException($"the file '{full}' cannot be read: access is denied", ex) { Path = full },
            _ => new TextFileException($"the file '{full}' cannot be read: {ex.Message}", ex) { Path = full },
        };
    }
}
