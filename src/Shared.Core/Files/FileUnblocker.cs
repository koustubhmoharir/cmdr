namespace Shared.Core;

/// <summary>
/// Removes the mark of a file that was downloaded from the internet, its Zone.Identifier stream (see <see cref="FileDetails.IsBlocked"/>). Safe to
/// call from any thread.
/// </summary>
/// <remarks>
/// NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on. The stream is deleted by the file's path with ":Zone.Identifier".
/// Elsewhere that path is an ordinary file beside the file.
/// </remarks>
public static class FileUnblocker
{
    /// <summary>
    /// Removes the mark of one file. The file's content and attributes are not changed, and a file without a mark is a success. A symbolic link
    /// is followed to its final target, whose mark is the one the list shows.
    /// </summary>
    /// <param name="path">The file, or a link to it.</param>
    /// <returns>Null on success, else a short reason for the user.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public static string? Unblock(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        bool readOnly = false;
        try
        {
            // Reading a stream follows a link, but deleting one does not.
            string target = SymbolicLinks.TargetOf(path) ?? path;
            if (Directory.Exists(target)) return "is a folder";
            if (!File.Exists(target)) return "does not exist";

            // NOT VERIFIED ON WINDOWS: a read-only file is expected to refuse the deletion with access denied.
            readOnly = (File.GetAttributes(target) & FileAttributes.ReadOnly) != 0;
            File.Delete(target + ":Zone.Identifier");
            return FileDetailsReader.ReadBlocked(target) == true ? "is still blocked" : null;
        }
        catch (UnauthorizedAccessException)
        {
            return readOnly ? "is read-only" : "access denied";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return ex.Message;
        }
    }
}
