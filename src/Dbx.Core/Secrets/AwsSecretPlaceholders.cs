using System.Text;

namespace Dbx.Core.Secrets;

/// <summary>
/// Placeholder syntax, following SheetKraft and cmdr: <c>${aws-secret:name-or-arn[#json-key]}</c> anywhere in a value, and
/// <c>$${</c> for a literal <c>${</c>. Any other <c>${</c> is kept as written. A placeholder is not secret, so it can be
/// shown and edited; only the value it refers to is secret.
/// </summary>
public static class AwsSecretPlaceholders
{
    /// <summary>The text that starts an AWS secret placeholder.</summary>
    public const string Prefix = "${aws-secret:";

    /// <summary>
    /// True when the text has an aws-secret placeholder or a <c>$${</c> escape. Text without either is used exactly as
    /// written, including any other <c>${...}</c>. Null is treated as text without a placeholder.
    /// </summary>
    /// <param name="text">The text to check.</param>
    public static bool MayContainPlaceholder(string? text) =>
        text != null && (text.IndexOf(Prefix, StringComparison.Ordinal) >= 0 || text.IndexOf("$${", StringComparison.Ordinal) >= 0);

    /// <summary>
    /// True when the whole value is exactly one placeholder, so it can be shown instead of being masked. A value with
    /// anything else around the placeholder, two placeholders, or a malformed placeholder is not single.
    /// </summary>
    /// <param name="value">The value to check; null is not a placeholder.</param>
    public static bool IsSinglePlaceholder(string? value)
    {
        if (value == null || !value.StartsWith(Prefix, StringComparison.Ordinal) || !value.EndsWith("}", StringComparison.Ordinal))
            return false;
        try
        {
            var parts = Parse(value, "value");
            return parts.Count == 1 && parts[0].Ref != null;
        }
        catch (AwsSecretException)
        {
            return false;
        }
    }

    /// <summary>
    /// Checks the placeholders in a text without resolving them. Throws for a malformed aws-secret placeholder (no closing
    /// brace, empty id, empty key after '#', spaces around the id, or an invalid ARN). Text without a placeholder passes.
    /// Used by configuration checks that must not contact AWS.
    /// </summary>
    /// <param name="text">The text to check.</param>
    /// <param name="context">Names the setting or connection in the error message, for example "Configuration key 'Db'".</param>
    /// <exception cref="AwsSecretException">The placeholder is malformed. The message does not contain any secret value.</exception>
    public static void Validate(string text, string context)
    {
        if (MayContainPlaceholder(text))
            Parse(text, context);
    }

    /// <summary>
    /// The distinct secret names or ARNs of the valid placeholders in a text, in the order each first appears. A text without a
    /// placeholder has none. Used by configuration checks, which must not contact AWS, to see which secrets a value refers to.
    /// </summary>
    /// <param name="text">The text to read.</param>
    /// <param name="context">Names the setting or connection in the error message for a malformed placeholder.</param>
    /// <returns>The secret ids, compared ordinally.</returns>
    /// <exception cref="AwsSecretException">A placeholder is malformed. The message does not contain any secret value.</exception>
    public static IReadOnlyList<string> SecretIds(string text, string context)
    {
        ArgumentNullException.ThrowIfNull(text);
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (AwsSecretPart part in Parse(text, context))
        {
            if (part.Ref is { } secretRef && seen.Add(secretRef.SecretId))
                ids.Add(secretRef.SecretId);
        }
        return ids;
    }

    /// <summary>
    /// Splits a text into literal pieces and secret references. The pieces are in order and adjacent literal text is joined.
    /// </summary>
    /// <param name="text">The text to parse; it must not be null.</param>
    /// <param name="context">Names the setting or connection in error messages.</param>
    internal static List<AwsSecretPart> Parse(string text, string context)
    {
        var parts = new List<AwsSecretPart>();
        var literal = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, "$${", 0, 3) == 0)
            {
                literal.Append("${");
                i += 3;
            }
            else if (string.CompareOrdinal(text, i, Prefix, 0, Prefix.Length) == 0)
            {
                int close = text.IndexOf('}', i + Prefix.Length);
                if (close < 0)
                    throw new AwsSecretException($"{context} has an AWS secret placeholder without a closing '}}' at character {i + 1} (1-based).");
                var secretRef = ParseRef(text.Substring(i + Prefix.Length, close - i - Prefix.Length), context);
                if (literal.Length > 0)
                {
                    parts.Add(new AwsSecretPart(literal.ToString()));
                    literal.Clear();
                }
                parts.Add(new AwsSecretPart(secretRef));
                i = close + 1;
            }
            else
            {
                literal.Append(text[i]);
                i++;
            }
        }
        if (literal.Length > 0)
            parts.Add(new AwsSecretPart(literal.ToString()));
        return parts;
    }

    private static AwsSecretRef ParseRef(string body, string context)
    {
        string secretId = body;
        string? jsonKey = null;
        int hash = body.IndexOf('#');
        if (hash >= 0)
        {
            secretId = body.Substring(0, hash);
            jsonKey = body.Substring(hash + 1);
            if (jsonKey.Length == 0)
                throw new AwsSecretException($"{context} has an AWS secret placeholder with an empty JSON key after '#': '{Prefix}{body}}}'.");
        }
        if (secretId.Trim().Length == 0)
            throw new AwsSecretException($"{context} has an AWS secret placeholder without a secret name or ARN: '{Prefix}{body}}}'.");
        if (secretId.Trim() != secretId)
            throw new AwsSecretException($"{context} has an AWS secret placeholder whose secret name has leading or trailing spaces: '{Prefix}{body}}}'.");
        string? arnRegion = null;
        if (secretId.StartsWith("arn:", StringComparison.Ordinal))
        {
            // arn:partition:secretsmanager:region:account:secret:name
            var pieces = secretId.Split(':');
            if (pieces.Length < 7 || pieces[2] != "secretsmanager" || pieces[3].Length == 0 || pieces[5] != "secret")
                throw new AwsSecretException($"{context} has an AWS secret placeholder with an invalid Secrets Manager ARN: '{secretId}'.");
            arnRegion = pieces[3];
        }
        return new AwsSecretRef(secretId, jsonKey, arnRegion);
    }
}
