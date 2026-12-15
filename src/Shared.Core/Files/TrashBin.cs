using System.Globalization;
using System.Runtime.Versioning;
using System.Text;

namespace Shared.Core;

/// <summary>
/// The Trash that a <see cref="FileJob"/> moves items to. On Linux it follows the freedesktop.org Trash specification 1.0: the home trash
/// when the item is on the same device as it, otherwise the trash in the item's top directory. On Windows it is the Recycle Bin of the
/// item's drive. Other systems have no Trash that termex can use yet, so every item is set aside there.
/// </summary>
public static partial class TrashBin
{
    private const int MaxFreeNumber = 10000;
    private const string NoTrashOnThisSystem = "this system has no Trash that termex can use";
    private const string NoTrashOnThisFileSystem = "its file system has no Trash you can write to";
    private const string InfoHeader = "[Trash Info]";
    private const string UnescapedPunctuation = "-_.~!*'()/";
    private const string DeletionDateFormat = "yyyy-MM-dd'T'HH:mm:ss";
    private const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// A test hook. When it is set, it is the home trash folder instead of the real one. It is an <see cref="AsyncLocal{T}"/>, so a value
    /// set by one test reaches only that test's thread.
    /// </summary>
    internal static readonly AsyncLocal<string?> HomeTrashOverride = new();

    /// <summary>The name of the Trash for the user: "Recycle Bin" on Windows, otherwise "Trash".</summary>
    public static string Name => OperatingSystem.IsWindows() ? "Recycle Bin" : "Trash";

    /// <summary>
    /// Why the item cannot go to the Trash, or null when it can. It may create the trash folders, as the specification does, but it moves
    /// nothing. The reason does not name the item, so that a dialog can show it beside the item's name.
    /// </summary>
    /// <exception cref="FileNotFoundException">The item does not exist.</exception>
    /// <exception cref="IOException">The item or its folders cannot be read.</exception>
    public static string? Unavailable(string fullPath)
    {
        if (OperatingSystem.IsWindows())
        {
            RequireItem(fullPath);
            return RecycleBinUnavailable(fullPath);
        }

        if (!OperatingSystem.IsLinux())
        {
            return NoTrashOnThisSystem;
        }

        RequireItem(fullPath);
        return ChooseTrash(fullPath) is null ? NoTrashOnThisFileSystem : null;
    }

    /// <summary>
    /// Moves the item into the Trash as a whole, as one rename. A link is moved as the link. The item is recorded in the trash's info folder
    /// first, and that record is removed again if the move does not happen.
    /// </summary>
    /// <returns>Null when the item was moved. Otherwise the reason it cannot go to the Trash, and nothing was changed.</returns>
    /// <exception cref="FileNotFoundException">The item does not exist.</exception>
    /// <exception cref="IOException">The item could not be moved for a reason other than the Trash being unavailable, such as a read-only parent.</exception>
    /// <exception cref="UnauthorizedAccessException">The item or its parent cannot be written.</exception>
    internal static string? MoveToTrash(string fullPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return MoveToRecycleBin(fullPath);
        }

        if (!OperatingSystem.IsLinux())
        {
            return NoTrashOnThisSystem;
        }

        RequireItem(fullPath);
        string? root = ChooseTrash(fullPath);
        if (root is null)
        {
            return NoTrashOnThisFileSystem;
        }

        string filesFolder = Path.Join(root, "files");
        string infoFolder = Path.Join(root, "info");
        string name = Path.GetFileName(fullPath);
        for (int number = 1; number <= MaxFreeNumber; number++)
        {
            string trashedName = NumberedName(name, number);
            string infoPath = Path.Join(infoFolder, trashedName + ".trashinfo");
            if (!TryClaimInfo(infoPath, InfoText(fullPath, DateTime.Now)))
            {
                continue;
            }

            try
            {
                switch (FileJobRun.TryRename(fullPath, Path.Join(filesFolder, trashedName), replace: false))
                {
                    case FileJobRun.RenameOutcome.Renamed:
                        return null;

                    case FileJobRun.RenameOutcome.Taken:
                        DeleteQuietly(infoPath);
                        break;

                    case FileJobRun.RenameOutcome.CrossDevice:
                        DeleteQuietly(infoPath);
                        return NoTrashOnThisFileSystem;
                }
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                DeleteQuietly(infoPath);
                throw;
            }
        }

        throw new IOException($"No free name for '{name}' is left in the {Name}.");
    }

    /// <summary>
    /// The name a trashed item gets in the trash's files and info folders. Number 1 keeps the name. Later numbers go before the extension, so
    /// that "notes.txt" becomes "notes.2.txt", and at the end of a name that has no extension, such as "Makefile" or ".bashrc".
    /// </summary>
    internal static string NumberedName(string name, int number)
    {
        if (number == 1)
        {
            return name;
        }

        string index = number.ToString(CultureInfo.InvariantCulture);
        int dot = name.LastIndexOf('.');
        return dot <= 0 ? $"{name}.{index}" : $"{name[..dot]}.{index}{name[dot..]}";
    }

    /// <summary>
    /// The text of a trashinfo file: the absolute path of the item, percent-encoded, and the time it was deleted, in local time. The
    /// path's UTF-8 bytes are encoded in uppercase hex, except letters, digits and the characters "-_.~!*'()/".
    /// </summary>
    internal static string InfoText(string fullPath, DateTime localTime)
    {
        string deletionDate = localTime.ToString(DeletionDateFormat, CultureInfo.InvariantCulture);
        return $"{InfoHeader}\nPath={EncodePath(fullPath)}\nDeletionDate={deletionDate}\n";
    }

    /// <summary>
    /// The trash folder in a top directory for a user: <c>$topdir/.Trash/$uid</c> when <c>$topdir/.Trash</c> is a real folder with the sticky
    /// bit, otherwise <c>$topdir/.Trash-$uid</c>. A missing one is created with mode 0700. Null when none can be used.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static string? TopdirTrash(string topdir, uint uid)
    {
        string shared = Path.Join(topdir, ".Trash");
        string id = uid.ToString(CultureInfo.InvariantCulture);
        if (IsStickyFolder(shared))
        {
            return EnsureFolder(Path.Join(shared, id));
        }

        return EnsureFolder(Path.Join(topdir, ".Trash-" + id));
    }

    /// <summary>The trash that the item goes to, with its folders created, or null when there is none it can use.</summary>
    [UnsupportedOSPlatform("windows")]
    private static string? ChooseTrash(string fullPath)
    {
        long? device = FileEntry.Device(fullPath);
        if (device is null)
        {
            return null;
        }

        string? home = HomeTrash();
        if (home is not null && NearestDevice(home) == device)
        {
            return UseHomeTrash(home);
        }

        string? topdir = TopdirOf(fullPath, device.Value);
        if (topdir is null)
        {
            return null;
        }

        string? root = TopdirTrash(topdir, LinuxNative.GetEffectiveUserId());
        return root is not null && MakeTrashFolders(root) ? root : null;
    }

    /// <summary>The home trash: the test hook, else $XDG_DATA_HOME/Trash when that is absolute, else $HOME/.local/share/Trash.</summary>
    private static string? HomeTrash()
    {
        if (HomeTrashOverride.Value is { } test)
        {
            return test;
        }

        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (dataHome is not null && Path.IsPathFullyQualified(dataHome))
        {
            return Path.Join(dataHome, "Trash");
        }

        string? home = Environment.GetEnvironmentVariable("HOME");
        if (string.IsNullOrEmpty(home))
        {
            home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return string.IsNullOrEmpty(home) ? null : Path.Join(home, ".local", "share", "Trash");
    }

    /// <summary>The device of the path, or of its nearest existing ancestor when the path does not exist yet.</summary>
    private static long? NearestDevice(string path)
    {
        string? probe = path;
        while (probe is not null && FileEntry.Kind(probe) == EntryKind.Missing)
        {
            probe = Path.GetDirectoryName(probe);
        }

        return probe is null ? null : FileEntry.Device(probe);
    }

    /// <summary>Creates the home trash when it is missing, with its parent, and then its files and info folders.</summary>
    [UnsupportedOSPlatform("windows")]
    private static string? UseHomeTrash(string root)
    {
        try
        {
            if (!Directory.Exists(root))
            {
                string? parent = Path.GetDirectoryName(root);
                if (parent is null)
                {
                    return null;
                }

                Directory.CreateDirectory(parent);
                Directory.CreateDirectory(root, PrivateMode);
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }

        return MakeTrashFolders(root) ? root : null;
    }

    /// <summary>
    /// The topmost folder above the item that is on the item's device, which is the top directory of its file system. Null when the item
    /// is itself the top of its file system.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static string? TopdirOf(string fullPath, long device)
    {
        string? topdir = null;
        for (string? dir = Path.GetDirectoryName(fullPath); dir is not null && FileEntry.Device(dir) == device; dir = Path.GetDirectoryName(dir))
        {
            topdir = dir;
        }

        return topdir;
    }

    /// <summary>Whether the path is a real folder, not a link, with the sticky bit set. A path that cannot be read is not one.</summary>
    [UnsupportedOSPlatform("windows")]
    private static bool IsStickyFolder(string path)
    {
        try
        {
            return FileEntry.Kind(path) == EntryKind.Folder && (File.GetUnixFileMode(path) & UnixFileMode.StickyBit) != 0;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Returns the path when it is a real folder, creating it with mode 0700 when it is missing. Null when it is anything else.</summary>
    [UnsupportedOSPlatform("windows")]
    private static string? EnsureFolder(string path)
    {
        try
        {
            EntryKind kind = FileEntry.Kind(path);
            if (kind == EntryKind.Missing)
            {
                Directory.CreateDirectory(path, PrivateMode);
                return path;
            }

            return kind == EntryKind.Folder ? path : null;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Creates the files and info folders of a trash, with mode 0700. False when that cannot be done.</summary>
    [UnsupportedOSPlatform("windows")]
    private static bool MakeTrashFolders(string root)
    {
        try
        {
            Directory.CreateDirectory(Path.Join(root, "files"), PrivateMode);
            Directory.CreateDirectory(Path.Join(root, "info"), PrivateMode);
            return true;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Creates the trashinfo file, which claims the name in the info folder. False when the file already exists, so the caller tries the
    /// next name. Anything else that fails leaves no file behind, and is thrown.
    /// </summary>
    private static bool TryClaimInfo(string infoPath, string text)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(infoPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch (IOException) when (FileEntry.Kind(infoPath) != EntryKind.Missing)
        {
            return false;
        }

        using (stream)
        {
            try
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                DeleteQuietly(infoPath);
                throw;
            }
        }

        return true;
    }

    /// <summary>Removes a file, best effort. The caller has already failed or succeeded, so a failure here is not reported.</summary>
    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            // Best effort cleanup.
        }
    }

    /// <summary>Throws when the item does not exist, so that the caller's check is the one reported.</summary>
    private static void RequireItem(string fullPath)
    {
        if (FileEntry.Kind(fullPath) == EntryKind.Missing)
        {
            throw new FileNotFoundException($"'{fullPath}' does not exist.", fullPath);
        }
    }

    private static string EncodePath(string path)
    {
        var builder = new StringBuilder();
        foreach (byte b in Encoding.UTF8.GetBytes(path))
        {
            if (b < 0x80 && (char.IsAsciiLetterOrDigit((char)b) || UnescapedPunctuation.Contains((char)b)))
            {
                builder.Append((char)b);
            }
            else
            {
                builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }
}
