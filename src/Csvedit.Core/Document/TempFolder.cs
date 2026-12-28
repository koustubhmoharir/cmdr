using Shared.Core;

namespace Csvedit.Core.Document;

/// <summary>
/// A folder for one document's temp files: a <see cref="PrivateTempFolder"/> directly in the root, named <c>csvedit-&lt;8 hex&gt;.tmp</c>,
/// for the user only. A later start of the program finds the folders whose owner is gone with <see cref="CleanupStale"/>. Disposing
/// closes the lock and deletes the folder with its files.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    private const string Prefix = "csvedit-";

    private readonly PrivateTempFolder _folder;
    private bool _disposed;

    private TempFolder(PrivateTempFolder folder) => _folder = folder;

    /// <summary>The folder's full path.</summary>
    public string Path => _folder.Folder;

    /// <summary>Creates a new folder under root (and root itself when it is missing), with its lock file open.</summary>
    /// <exception cref="IOException">The folder or its lock file cannot be created.</exception>
    public static TempFolder Create(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        return new TempFolder(PrivateTempFolder.Create(root, Prefix));
    }

    /// <summary>A new file path inside the folder, named with prefix and a random part. The file is not created.</summary>
    public string NewFilePath(string prefix, string extension = ".csv")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return System.IO.Path.Combine(Path, prefix + Guid.NewGuid().ToString("N") + extension);
    }

    /// <summary>Creates a temp file, which only the user can read, and opens it.</summary>
    /// <exception cref="IOException">The file exists or cannot be created.</exception>
    public static FileStream CreateFile(string path, FileAccess access = FileAccess.Write, FileShare share = FileShare.None,
        FileOptions fileOptions = FileOptions.None)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = access, Share = share, Options = fileOptions };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    /// <summary>Closes the lock and deletes the folder with its files. A folder that cannot be deleted now is left behind.</summary>
    public void Dispose()
    {
        _disposed = true;
        _folder.Dispose();
    }

    /// <summary>
    /// Deletes the folders under root whose owner is gone, by the rules of <see cref="PrivateTempFolder.RemoveStale"/>. A folder whose lock
    /// is held is skipped. Never throws.
    /// </summary>
    public static void CleanupStale(string root)
    {
        if (string.IsNullOrEmpty(root)) return;
        PrivateTempFolder.RemoveStale(root, Prefix);
    }
}
