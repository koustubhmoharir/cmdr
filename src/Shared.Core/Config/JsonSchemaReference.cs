using System.Text.Json;

namespace Shared.Core;

/// <summary>
/// Reads the <c>$schema</c> member of a JSON configuration file, which names the schema the file is written against. Only the start of the
/// file is read, so that a file that is large, or that only looks like a configuration, costs little to check.
/// </summary>
public static class JsonSchemaReference
{
    /// <summary>The most bytes of a file that are read. A <c>$schema</c> member beyond them is not found.</summary>
    public const int MaxBytes = 4096;

    private const string Member = "$schema";

    /// <summary>
    /// The value of the top-level <c>$schema</c> member, or null when the file cannot be read or is not a regular file, is malformed before the member, or has no
    /// such member in the bytes that are read. Comments are skipped and trailing commas are allowed. A cut-off file is not an error. A UTF-8
    /// byte order mark is skipped. A UTF-16 file gives null. Only a string member of the root object counts; nested members are skipped.
    /// </summary>
    public static string? Read(string path)
    {
        // Opening a FIFO would block, so only a regular file is read.
        if (SpecialFile.IsKnownNotRegular(path))
        {
            return null;
        }

        byte[] buffer = new byte[MaxBytes];
        int length;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        ReadOnlySpan<byte> data = buffer.AsSpan(0, length);
        if (data.StartsWith(Utf8ByteOrderMark))
        {
            data = data[Utf8ByteOrderMark.Length..];
        }

        // isFinalBlock is false: the bytes end in the middle of the file, so running out of them is not an error.
        var reader = new Utf8JsonReader(data, isFinalBlock: false, new JsonReaderState(new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }));

        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    return null;
                }

                bool isSchema = reader.ValueTextEquals(Member);
                if (!reader.Read())
                {
                    return null;
                }

                if (isSchema)
                {
                    return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }

                // A value that is an object or an array is passed over whole; the member is not in it.
                if ((reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) && !reader.TrySkip())
                {
                    return null;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Malformed, or a string with invalid UTF-8 or an unpaired surrogate, which GetString refuses.
            return null;
        }

        return null;
    }

    /// <summary>
    /// True when the file's <c>$schema</c> names <paramref name="schemaUri"/>. The names are compared by their last segment: the part after the
    /// last <c>/</c> or <c>\</c>, without any query or fragment. So a path to a copy of the schema, or the same file at another URL, names it
    /// too, and so does the schema's own URL with an empty trailing <c>#</c>.
    /// </summary>
    public static bool Names(string path, string schemaUri)
    {
        string? reference = Read(path);
        string expected = LastSegment(schemaUri);
        return reference is not null && expected.Length > 0 && LastSegment(reference) == expected;
    }

    /// <summary>
    /// True when <paramref name="path"/> is an existing file with a <c>.json</c> or <c>.jsonc</c> extension whose <c>$schema</c> names
    /// <paramref name="schemaUri"/> (see <see cref="Names"/>). This is how an editor factory recognizes its configuration files.
    /// </summary>
    public static bool IsConfigFile(string path, string schemaUri) =>
        File.Exists(path)
        && new[] { ".json", ".jsonc" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
        && Names(path, schemaUri);

    private static string LastSegment(string reference)
    {
        int end = reference.IndexOfAny(['?', '#']);
        string bare = end >= 0 ? reference[..end] : reference;
        int slash = bare.LastIndexOfAny(['/', '\\']);
        return slash >= 0 ? bare[(slash + 1)..] : bare;
    }

    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];
}
