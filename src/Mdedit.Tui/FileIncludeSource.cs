using System.Security;
using Mdedit.Core;
using Mdedit.Core.Render;
using Shared.Core;

namespace Mdedit.Tui;

/// <summary>
/// The included files of a document, read from the folder of the document. Only a regular local file of at most <see cref="MaxBytes"/> that
/// decodes as text is shown (see <see cref="SourceText.Decode"/>); its line endings are kept. Nothing is cached: every call reads the file.
/// On Windows a file on another machine or a device is not read (see <see cref="ReachesElsewhere"/>).
/// </summary>
/// <param name="documentPath">The path of the document.</param>
internal sealed class FileIncludeSource(string documentPath) : IIncludeSource
{
    /// <summary>The size of the largest file that is included.</summary>
    internal const int MaxBytes = 1024 * 1024;

    private readonly string _folder = Path.GetDirectoryName(Path.GetFullPath(documentPath))!;

    /// <inheritdoc/>
    public string? Read(string target)
    {
        ArgumentNullException.ThrowIfNull(target);

        // A URL, or an empty target (see LinkTargets.Classify).
        if (LinkTargets.Classify(target) is LinkTarget.External)
        {
            return null;
        }

        try
        {
            string path = Path.GetFullPath(target, _folder);
            if (OperatingSystem.IsWindows() && ReachesElsewhere(path, _folder))
            {
                return null;
            }

            // Checked before the file is opened, since opening a FIFO would block.
            if (!IsRegularFile(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // One byte more than the limit is asked for, so that a file over it is told apart, whatever length it reports.
            var bytes = new byte[MaxBytes + 1];
            int length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return length > MaxBytes ? null : SourceText.Decode(bytes.AsSpan(0, length), path).Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException or TextFileException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether opening a full Windows path would contact another machine or a device because of what a document says: a device
    /// path such as <c>\\.\name</c>, or a UNC path, unless the document itself lies on that same share.
    /// </summary>
    /// <param name="path">The full path of the file to include.</param>
    /// <param name="documentFolder">The full path of the document's folder.</param>
    internal static bool ReachesElsewhere(string path, string documentFolder)
    {
        string file = Plain(path);
        if (!file.StartsWith('\\'))
        {
            return false;
        }

        if (!file.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // \??\ names a device too; another path from one backslash is on the current drive.
            return file.StartsWith(@"\??\", StringComparison.Ordinal);
        }

        return Share(file) is not { } share
            || !string.Equals(share, Share(Plain(documentFolder)), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path with backslashes, and without the long form's prefix before a drive or a share.</summary>
    private static string Plain(string path)
    {
        string plain = path.Replace('/', '\\');
        if (plain.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + plain[8..];
        }

        return plain.StartsWith(@"\\?\", StringComparison.Ordinal) && plain.Length > 5 && plain[5] == ':' ? plain[4..] : plain;
    }

    /// <summary>The <c>server\share</c> of a UNC path, or null for a device path or any other.</summary>
    private static string? Share(string path)
    {
        if (!path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        string[] parts = path[2..].Split('\\');
        return parts.Length >= 2 && parts[0] is not ("" or "." or "?") && parts[1].Length > 0 ? parts[0] + '\\' + parts[1] : null;
    }

    // On Linux a file has an identity only when it is a regular file, and reading it does not open the file. Elsewhere the file must exist,
    // and on macOS a FIFO therefore passes and opening it blocks.
    internal static bool IsRegularFile(string path) => OperatingSystem.IsLinux() ? FileIdentity.TryGet(path) is not null : File.Exists(path);
}
