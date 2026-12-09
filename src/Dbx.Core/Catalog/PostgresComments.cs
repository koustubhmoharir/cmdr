using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Dbx.Core.Catalog;

/// <summary>
/// Reads the metadata of a PostgreSQL object from its comment (<c>obj_description</c>, <c>col_description</c>). A comment that is
/// exactly one JSON object is shown as its top-level members, in document order; any other comment is one entry, under the key
/// <c>comment</c>, as written. The format is the one <c>ckiecho/sqla</c> writes: its <c>decodePostgresMetadata</c> decodes exactly
/// one JSON object, and so does this.
/// </summary>
internal static class PostgresComments
{
    /// <summary>The key of a comment that is not a JSON object.</summary>
    public const string CommentKey = "comment";

    /// <summary>
    /// Strict JSON: no comments and no trailing commas. <see cref="JsonDocument"/> itself refuses anything but white space after the
    /// one value.
    /// </summary>
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>
    /// Nested values are written compactly, but their text stays as the author wrote it: non-ASCII characters are not escaped.
    /// </summary>
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// The metadata entries of a comment. A null or empty comment has none. A comment that is exactly one JSON object gives one entry
    /// per top-level member, duplicates included: a string value as it is, any other value as compact JSON (numbers as written, so
    /// <c>1.50</c> stays <c>1.50</c>, and <c>null</c> gives <c>null</c>). Any other comment, including a JSON array or string, gives
    /// one entry with the key <c>comment</c>.
    /// </summary>
    /// <param name="comment">The comment as the database gives it; null when there is none.</param>
    /// <returns>The entries, in document order.</returns>
    public static IReadOnlyList<MetadataEntry> Parse(string? comment)
    {
        if (string.IsNullOrEmpty(comment))
        {
            return [];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(comment, Options);
        }
        catch (JsonException)
        {
            // Not JSON, or nested deeper than the parser allows: the comment is shown as written.
            return [new MetadataEntry(CommentKey, comment)];
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return [new MetadataEntry(CommentKey, comment)];
            }

            var entries = new List<MetadataEntry>();
            foreach (JsonProperty property in root.EnumerateObject())
            {
                entries.Add(new MetadataEntry(property.Name, ValueText(property.Value)));
            }

            return entries;
        }
    }

    /// <summary>The text of a member's value: a string as it is, any other value as compact JSON.</summary>
    /// <param name="value">The value.</param>
    private static string ValueText(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
