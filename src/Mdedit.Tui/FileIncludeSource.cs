using System.Security;
using Mdedit.Core;
using Mdedit.Core.Render;
using Shared.Core;

namespace Mdedit.Tui;

/// <summary>
/// The included files of a document, read from the folder of the document. Only a regular local file of at most <see cref="MaxBytes"/> that
/// decodes as text is shown (see <see cref="SourceText.Decode"/>); its line endings are kept. Nothing is cached: every call reads the file.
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

    // On Linux a file has an identity only when it is a regular file, and reading it does not open the file. Elsewhere the file must exist.
    private static bool IsRegularFile(string path) => OperatingSystem.IsLinux() ? FileIdentity.TryGet(path) is not null : File.Exists(path);
}
