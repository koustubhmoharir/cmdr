using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Reads schema documents from <c>file:</c> URIs. Other schemes are not this source's and return null. A file that does not exist
/// returns null, so that the next source can answer. A file that exists but cannot be read (a folder, access denied, an I/O error)
/// is a <see cref="CfgeditException"/>. The bytes are decoded as <see cref="CfgeditText.Decode"/> decodes a config file: BOM and
/// UTF-16 included.
/// </summary>
public sealed class FileSchemaSource : ISchemaSource
{
    private readonly int _maxBytes;

    /// <summary>Creates the source.</summary>
    /// <param name="maxBytes">The largest file, in bytes, that is read. A larger file is a <see cref="CfgeditException"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is not positive.</exception>
    public FileSchemaSource(int maxBytes = SchemaResolver.MaxDocumentBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _maxBytes = maxBytes;
    }

    /// <summary>The text of the schema file, or null when the URI is not a <c>file:</c> URI or the file does not exist.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <exception cref="CfgeditException">
    /// The file is a folder, is larger than the limit, cannot be read, or cannot be decoded. <see cref="CfgeditException.Path"/> is
    /// the URI string.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public string? Load(Uri uri)
    {
        Uri key = SchemaUris.DocumentKey(uri);
        if (!key.IsFile)
        {
            return null;
        }

        string path = key.LocalPath;
        string name = key.AbsoluteUri;
        if (Directory.Exists(path))
        {
            throw new CfgeditException($"the schema '{name}' is a folder, not a file") { Path = name };
        }

        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > _maxBytes)
            {
                throw SchemaLimits.TooLarge(key, _maxBytes);
            }

            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new CfgeditException($"the schema '{name}' cannot be read: access is denied", ex) { Path = name };
        }
        catch (IOException ex)
        {
            throw new CfgeditException($"the schema '{name}' cannot be read: {ex.Message}", ex) { Path = name };
        }

        return CfgeditText.Decode(bytes, name).Text;
    }
}
