using System.Text.Json;

namespace Shared.Core;

/// <summary>
/// The folders whose projects and configuration files may execute code: the list kept in the user's profile (see <see cref="DefaultStorePathFor"/>).
/// A trust covers the files in its folder and in the folders below it. Every question reads the store again, so that two applications
/// running at the same time see each other's answers. Has no user interface.
/// </summary>
public sealed class TrustedFolders
{
    private static readonly byte[] Utf8ByteOrderMark = [0xEF, 0xBB, 0xBF];

    /// <summary>Creates the list over a store file. The file need not exist.</summary>
    /// <param name="storePath">The store file. Not empty.</param>
    /// <exception cref="ArgumentException"><paramref name="storePath"/> is <c>null</c> or empty.</exception>
    public TrustedFolders(string storePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(storePath);
        StorePath = Path.GetFullPath(storePath);
    }

    /// <summary>The store file this list is read from and saved to.</summary>
    public string StorePath { get; }

    /// <summary>
    /// The store location for an application: <c>trusted.json</c> in the folder of <see cref="RecentFiles.DefaultStorePathFor"/>. Null when
    /// that location is unknown.
    /// </summary>
    /// <param name="appName">The application's folder name in the local application data folder. Not empty.</param>
    public static string? DefaultStorePathFor(string appName)
    {
        string? recent = RecentFiles.DefaultStorePathFor(appName);
        return recent is null ? null : Path.Combine(Path.GetDirectoryName(recent)!, "trusted.json");
    }

    /// <summary>Logvu scripts and Termex language servers share the existing Logvu approvals.</summary>
    public static TrustedFolders? ForCodeExecution() =>
        DefaultStorePathFor("logvu") is { } path ? new TrustedFolders(path) : null;

    /// <summary>
    /// The folder a trust for a file is given to: the closest folder, from the file's own folder upwards, that holds a <c>.git</c> entry,
    /// or the file's own folder when there is none. The file's links are resolved first, so that a link cannot carry trust to another
    /// folder.
    /// </summary>
    /// <param name="filePath">The configuration file.</param>
    /// <exception cref="IOException">A link on the path cannot be resolved.</exception>
    /// <exception cref="UnauthorizedAccessException">A folder on the path cannot be searched.</exception>
    public static string FolderFor(string filePath)
    {
        return RepositoryOrFolder(Path.GetDirectoryName(PhysicalPath.Resolve(Path.GetFullPath(filePath)))!);
    }

    /// <summary>The nearest repository containing a directory, or the physical directory itself.</summary>
    public static string RepositoryOrFolder(string directory)
    {
        string folder = PhysicalPath.Resolve(directory);
        for (string? current = folder; current is not null; current = Path.GetDirectoryName(current))
        {
            if (GitEntry.Exists(current))
            {
                return current;
            }
        }

        return folder;
    }

    /// <summary>
    /// Whether the file's folder, or a folder above it, is trusted. The comparison is by whole path segments, so a trusted <c>/a/b</c> does
    /// not trust <c>/a/bc</c>. A store that cannot be read trusts nothing, and so does a file that cannot be resolved.
    /// </summary>
    /// <param name="filePath">The configuration file.</param>
    public bool IsTrusted(string filePath)
    {
        try
        {
            string? folder = Path.GetDirectoryName(PhysicalPath.Resolve(Path.GetFullPath(filePath)));
            if (folder is null)
            {
                return false;
            }

            return IsDirectoryTrusted(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Check the actual directory, including inherited trust and resolving links.</summary>
    public bool IsDirectoryTrusted(string directory)
    {
        try
        {
            string folder = PhysicalPath.Resolve(directory);
            if (!TryRead(out List<string> trusted)) return false;
            StringComparer comparer = PathComparison.Comparer;
            for (string? current = folder; current is not null; current = Path.GetDirectoryName(current))
            {
                if (trusted.Any(entry => comparer.Equals(entry, current)))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Adds a folder to the list and saves it. The store is read again first, so the entries that another application added meanwhile are
    /// kept. A store that exists but cannot be read is not overwritten, and nothing is saved then. A folder that is not fully qualified is
    /// not added.
    /// </summary>
    /// <param name="folder">The folder to trust, fully qualified.</param>
    /// <returns>True when the folder is in the saved list; false instead of throwing when it is not.</returns>
    public bool TryTrust(string folder) => Update(folder, add: true);

    /// <summary>Removes only the named approval, preserving separately approved children.</summary>
    public bool TryRemove(string folder) => Update(folder, add: false);

    private bool Update(string folder, bool add)
    {
        try
        {
            string? normalized = Normalize(folder);
            if (normalized is null || !TryRead(out List<string> trusted))
            {
                return false;
            }

            StringComparer comparer = PathComparison.Comparer;
            if (!add)
            {
                if (trusted.RemoveAll(entry => comparer.Equals(entry, normalized)) == 0) return true;
            }
            else if (!trusted.Any(entry => comparer.Equals(entry, normalized)))
            {
                trusted.Add(normalized);
            }

            var data = new TrustedFoldersData { Folders = trusted.Cast<string?>().ToList() };
            AtomicFile.Write(StorePath, JsonSerializer.SerializeToUtf8Bytes(data, TrustedFoldersJsonContext.Default.TrustedFoldersData));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the folders of the store. A missing store is an empty list and a clean read. A store that cannot be read or parsed gives an
    /// empty list and false. Entries that are null, blank or not fully qualified are dropped, and so are duplicates.
    /// </summary>
    public bool TryRead(out List<string> folders)
    {
        folders = [];
        if (!File.Exists(StorePath))
        {
            return true;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(StorePath);
            if (bytes.AsSpan().StartsWith(Utf8ByteOrderMark))
            {
                bytes = bytes[Utf8ByteOrderMark.Length..];
            }

            TrustedFoldersData? data = JsonSerializer.Deserialize(bytes, TrustedFoldersJsonContext.Default.TrustedFoldersData);
            if (data is null)
            {
                return false;
            }

            StringComparer comparer = PathComparison.Comparer;
            foreach (string? entry in data.Folders ?? [])
            {
                if (Normalize(entry) is { } normalized && !folders.Any(existing => comparer.Equals(existing, normalized)))
                {
                    folders.Add(normalized);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            folders = [];
            return false;
        }
    }

    /// <summary>The folder as an entry is kept: fully qualified, with no trailing separator. Null for an entry that is not a fully qualified path.</summary>
    private static string? Normalize(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

// The on-disk shape: { "folders": [ ... ] }. Entries are nullable so that a null entry in the file can be read and dropped.
internal sealed class TrustedFoldersData
{
    public List<string?>? Folders { get; set; }
}
