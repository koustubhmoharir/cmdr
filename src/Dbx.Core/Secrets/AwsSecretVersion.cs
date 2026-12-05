using System.Text.Json;

namespace Dbx.Core.Secrets;

/// <summary>
/// One version of a secret as returned by Secrets Manager. Keeps the version id (used to see whether a re-fetch found a new
/// version) and the secret string; the fields of a JSON secret are parsed on first use and the result is cached.
/// </summary>
public sealed class AwsSecretVersion
{
    /// <summary>Creates a version.</summary>
    /// <param name="versionId">The Secrets Manager version id.</param>
    /// <param name="secretString">The SecretString, or null for a binary secret (which placeholders cannot use).</param>
    public AwsSecretVersion(string versionId, string? secretString)
    {
        VersionId = versionId;
        SecretString = secretString;
    }

    /// <summary>The Secrets Manager version id.</summary>
    public string VersionId { get; }

    /// <summary>The secret text, or null for a binary secret. This is secret; it is never shown or logged.</summary>
    public string? SecretString { get; }

    private volatile Dictionary<string, JsonField>? fields;

    /// <summary>
    /// Returns the text a placeholder refers to: the whole secret string when there is no JSON key, otherwise the string
    /// value of that key. Keys are matched case-sensitively. When a JSON object has the same key twice, the last occurrence
    /// is used, as Newtonsoft's JObject.Load did in SheetKraft.
    /// </summary>
    /// <param name="secretRef">The placeholder being expanded.</param>
    /// <param name="region">The region the version was read from, for the error message.</param>
    /// <param name="context">Names the setting or connection in error messages.</param>
    /// <exception cref="AwsSecretException">
    /// The secret is binary, is not a JSON object (including trailing content after the object), has no such key, or the
    /// key's value is not a JSON string. The messages never contain the secret value.
    /// </exception>
    internal string Value(AwsSecretRef secretRef, string region, string context)
    {
        string where = $"{context} uses {secretRef.Describe()} (region {region})";
        if (SecretString == null)
            throw new AwsSecretException($"{where}, which is a binary secret. Only secrets with a SecretString are supported.");
        if (secretRef.JsonKey == null)
            return SecretString;
        var parsed = fields;
        if (parsed == null)
        {
            parsed = ParseObject(SecretString, where);
            fields = parsed;
        }
        if (!parsed.TryGetValue(secretRef.JsonKey, out var field))
            throw new AwsSecretException($"{where}, but the secret has no key '{secretRef.JsonKey}'.");
        if (field.Kind != JsonValueKind.String)
            throw new AwsSecretException($"{where}, but the value of key '{secretRef.JsonKey}' is not a string.");
        return field.Text!;
    }

    private static Dictionary<string, JsonField> ParseObject(string text, string where)
    {
        string notObject = $"{where}, but the secret value is not a JSON object.";
        JsonDocument document;
        try
        {
            // Comments are skipped (Newtonsoft accepted them); trailing content after the value is rejected by JsonDocument.
            document = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            throw new AwsSecretException(notObject);
        }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new AwsSecretException(notObject);
            var result = new Dictionary<string, JsonField>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                result[property.Name] = JsonField.From(property.Value);
            return result;
        }
    }

    /// <summary>A member of the parsed secret object: its kind, and its text when it is a string.</summary>
    private readonly struct JsonField
    {
        private JsonField(JsonValueKind kind, string? text)
        {
            Kind = kind;
            Text = text;
        }

        public JsonValueKind Kind { get; }

        public string? Text { get; }

        public static JsonField From(JsonElement element) =>
            new JsonField(element.ValueKind, element.ValueKind == JsonValueKind.String ? element.GetString() : null);
    }
}
