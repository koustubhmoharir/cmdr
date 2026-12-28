using System.Text;

namespace Shared.Core;

/// <summary>
/// One item to add to an archive. <see cref="Path"/> is its path, below the folder that it is added to, and <see cref="DiskPath"/> is the file
/// or folder on disk that it comes from. Its content is read when the archive is saved, so <see cref="Size"/> is only what the disk said.
/// </summary>
internal sealed record ArchiveAddedItem(
    string Path,
    string DiskPath,
    ArchiveNodeKind Kind,
    long Size,
    DateTime? ModifiedUtc,
    UnixFileMode? Mode,
    string? LinkTarget);

/// <summary>
/// The items on disk that are to be added to an archive: the chosen files and folders, with everything below the folders. It is read on a
/// worker thread, since walking a large folder takes long. Symbolic links are added as links and never followed. Devices, pipes and sockets
/// cannot be added, and are listed in <see cref="Refused"/>.
/// </summary>
public sealed class ArchiveAddition
{
    // A folder nested deeper than this is refused, so that a made-up tree cannot take the stack or the time.
    private const int MaxDepth = 256;

    private ArchiveAddition(IReadOnlyList<ArchiveAddedItem> items, IReadOnlyList<FileJobError> refused)
    {
        Items = items;
        Refused = refused;
    }

    /// <summary>The items in the order they are added: each folder before what is in it.</summary>
    internal IReadOnlyList<ArchiveAddedItem> Items { get; }

    /// <summary>The number of items, folders included.</summary>
    public int Count => Items.Count;

    /// <summary>The items that cannot be added, with the reason for each.</summary>
    public IReadOnlyList<FileJobError> Refused { get; }

    /// <summary>
    /// Reads the items on disk. Each path is added under its own name, so a folder keeps its name in the archive.
    /// </summary>
    /// <param name="diskPaths">The files and folders to add.</param>
    /// <param name="cancellation">Stops the walk.</param>
    /// <exception cref="FileNotFoundException">One of the paths is not there.</exception>
    /// <exception cref="OperationCanceledException">The walk was cancelled.</exception>
    public static ArchiveAddition Read(IReadOnlyList<string> diskPaths, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(diskPaths);
        var items = new List<ArchiveAddedItem>();
        var refused = new List<FileJobError>();
        foreach (string given in diskPaths)
        {
            cancellation.ThrowIfCancellationRequested();
            string full = Path.GetFullPath(given);
            if (!File.Exists(full) && !Directory.Exists(full) && !IsLink(full))
            {
                throw new FileNotFoundException($"'{Path.GetFileName(full)}' is not there.", full);
            }

            Walk(full, Path.GetFileName(Path.TrimEndingDirectorySeparator(full)), items, refused, cancellation, depth: 0);
        }

        return new ArchiveAddition(items, refused);
    }

    /// <summary>
    /// Whether the path is an existing regular file, which is the only kind whose content is read. On Linux a pipe, a device or a socket is not
    /// one, and the check does not open the file, so it does not block on a pipe.
    /// </summary>
    internal static bool IsRegularFile(string path) => OperatingSystem.IsLinux() ? FileIdentity.TryGet(path) is not null : File.Exists(path);

    /// <summary>
    /// Walks one item and everything below it. An item that cannot be read, for example because it vanished during the walk, is one refused
    /// item, and the walk goes on with the rest.
    /// </summary>
    private static void Walk(
        string diskPath,
        string relative,
        List<ArchiveAddedItem> items,
        List<FileJobError> refused,
        CancellationToken cancellation,
        int depth)
    {
        try
        {
            WalkItem(diskPath, relative, items, refused, cancellation, depth);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            refused.Add(new FileJobError(diskPath, $"'{relative}' cannot be read, so it is left out: {ex.Message}"));
        }
    }

    private static void WalkItem(
        string diskPath,
        string relative,
        List<ArchiveAddedItem> items,
        List<FileJobError> refused,
        CancellationToken cancellation,
        int depth)
    {
        cancellation.ThrowIfCancellationRequested();
        if (depth > MaxDepth)
        {
            refused.Add(new FileJobError(diskPath, $"'{relative}' is nested in too many folders"));
            return;
        }

        var info = new FileInfo(diskPath);
        if (info.LinkTarget is { } target)
        {
            items.Add(new ArchiveAddedItem(relative, diskPath, ArchiveNodeKind.Link, Encoding.UTF8.GetByteCount(target), info.LastWriteTimeUtc, null, target));
            return;
        }

        UnixFileMode? mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(diskPath);
        if (Directory.Exists(diskPath))
        {
            items.Add(new ArchiveAddedItem(relative, diskPath, ArchiveNodeKind.Folder, 0, new DirectoryInfo(diskPath).LastWriteTimeUtc, mode, null));
            string[] names;
            try
            {
                names = Directory.GetFileSystemEntries(diskPath).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal).ToArray();
            }
            catch (IOException ex)
            {
                refused.Add(new FileJobError(diskPath, $"'{relative}' cannot be read: {ex.Message}"));
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                refused.Add(new FileJobError(diskPath, $"'{relative}' cannot be read: {ex.Message}"));
                return;
            }

            foreach (string name in names)
            {
                Walk(Path.Combine(diskPath, name), relative + "/" + name, items, refused, cancellation, depth + 1);
            }

            return;
        }

        if (IsRegularFile(diskPath))
        {
            items.Add(new ArchiveAddedItem(relative, diskPath, ArchiveNodeKind.File, info.Length, info.LastWriteTimeUtc, mode, null));
            return;
        }

        if (File.Exists(diskPath) || IsLink(diskPath))
        {
            refused.Add(new FileJobError(diskPath, $"'{relative}' is a device, a pipe or a socket, which cannot be added"));
            return;
        }

        refused.Add(new FileJobError(diskPath, $"'{relative}' is not there any more"));
    }

    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;
}
