using System.Data.Common;
using System.Globalization;
using System.Text;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;

namespace Dbx.Core.Config;

/// <summary>
/// Hides the secret parts of a connection string before it is shown. A value of a password keyword, or of a keyword that looks
/// sensitive, is shown as <c>********</c>. The one exception is a value that is exactly one secret placeholder: a reference is not
/// secret, so it is shown as written. An empty value stays empty, so the user can see that no password is set. dbx shows connection
/// strings only through this class, so that no password reaches the screen, a log or a message.
/// </summary>
public static class ConnectionStringMask
{
    /// <summary>The text that replaces a sensitive value.</summary>
    public const string Hidden = "********";

    /// <summary>What is shown for a connection string that does not parse. The string itself is never shown.</summary>
    public const string Invalid = "(invalid connection string)";

    /// <summary>
    /// Returns the connection string with its sensitive values hidden. The text is kept as written: only the raw value of each
    /// hidden pair is replaced, so the keywords, spacing and quoting of the rest are unchanged. When the text cannot be read or the
    /// masked text does not read back as expected, the result is the generic builder's rebuilt string instead, with the same hiding.
    /// </summary>
    /// <param name="provider">The provider whose password keywords apply, or null. The name rule applies either way.</param>
    /// <param name="connectionString">The connection string, possibly with secret placeholders.</param>
    /// <returns>The masked string, or <see cref="Invalid"/> when the string does not parse.</returns>
    public static string Mask(ProviderInfo? provider, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        DbConnectionStringBuilder? builder = TryParse(connectionString);
        if (builder is null)
        {
            return Invalid;
        }

        ConnectionStringText? text = ConnectionStringText.TryParse(connectionString);
        if (text is not null)
        {
            string masked = MaskText(provider, text);
            if (ReadsAsMasked(provider, builder, masked))
            {
                return masked;
            }
        }

        return RebuildMasked(provider, builder);
    }

    /// <summary>
    /// Rebuilds the connection string the user edited, from the masked text they edited and the string that is stored. Returns
    /// <paramref name="stored"/> itself when the edited text is the masked text of it. Otherwise each <c>********</c> value of a
    /// sensitive keyword is replaced with the stored raw value of that keyword (quotes included), and all other text of the edited
    /// text is kept as typed. A new password is therefore typed in place of the hidden value, and removing the keyword removes it.
    /// </summary>
    /// <param name="provider">The provider whose password keywords apply, or null.</param>
    /// <param name="stored">The connection string as stored.</param>
    /// <param name="edited">The text the user edited, from the masked text.</param>
    /// <returns>The connection string to store.</returns>
    /// <exception cref="DbxException">The edited text is not a connection string, a hidden value has no stored password to take, or the
    /// result cannot be rebuilt. The messages never contain a connection string or a password.</exception>
    public static string Unmask(ProviderInfo? provider, string stored, string edited)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(edited);
        if (edited == Mask(provider, stored))
        {
            return stored;
        }

        ConnectionStringText editedText = ConnectionStringText.TryParse(edited)
            ?? throw new DbxException("the connection string is not a valid connection string");
        ConnectionStringText? storedText = ConnectionStringText.TryParse(stored);

        var edits = new List<(TextSpan Span, string Text)>();
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ConnectionStringEntry entry in editedText.Entries)
        {
            bool hidden = entry.Value == Hidden && IsSensitiveKeyword(provider, entry.Key);
            if (!hidden)
            {
                expected.Remove(entry.Key);
                continue;
            }

            ConnectionStringEntry? source = storedText?.Last(entry.Key);
            if (source is null || source.Value.Length == 0)
            {
                throw new DbxException(
                    $"keyword '{entry.Keyword}' shows {Hidden} but no password is stored for it; type the password or remove the keyword");
            }

            edits.Add((entry.ValueSpan, storedText!.Text.Substring(source.ValueSpan.Start, source.ValueSpan.Length)));
            expected[entry.Key] = source.Value;
        }

        string result = ConnectionStringText.ReplaceSpans(editedText.Text, edits);
        DbConnectionStringBuilder? rebuilt = TryParse(result);
        if (rebuilt is null)
        {
            throw new DbxException("the connection string could not be rebuilt");
        }

        foreach ((string key, string value) in expected)
        {
            if (!string.Equals(Value(rebuilt, key), value, StringComparison.Ordinal))
            {
                throw new DbxException("the connection string could not be rebuilt");
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the connection string with one keyword set to a value, for the password that the dialog types apart from the string.
    /// The last occurrence of the keyword is replaced, and any earlier occurrence is removed with its separator, so the builder reads
    /// exactly the new value. A keyword that does not occur is appended. The value is quoted where the builder needs it.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="keyword">The keyword, compared ignoring case and surrounding spaces. It is written as given (a '=' is escaped).</param>
    /// <param name="value">The value to set. An empty value leaves the keyword without a value, as the builder does.</param>
    /// <returns>The connection string with the value set.</returns>
    /// <exception cref="DbxException">The string is not a connection string, the keyword is empty, or the result cannot be rebuilt.
    /// The messages never contain the connection string or the value.</exception>
    public static string WithValue(string connectionString, string keyword, string value)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        ArgumentNullException.ThrowIfNull(keyword);
        ArgumentNullException.ThrowIfNull(value);

        string name = keyword.Trim();
        if (name.Length == 0)
        {
            throw new DbxException("the keyword of a connection string value is empty");
        }

        ConnectionStringText text = ConnectionStringText.TryParse(connectionString)
            ?? throw new DbxException("the connection string is not a valid connection string");
        DbConnectionStringBuilder original = TryParse(connectionString)
            ?? throw new DbxException("the connection string is not a valid connection string");

        string key = ConnectionStringText.NormalizeKey(name);
        var pair = new StringBuilder();
        DbConnectionStringBuilder.AppendKeyValuePair(pair, name, value);
        var edits = new List<(TextSpan Span, string Text)>();
        string result;
        List<ConnectionStringEntry> matches = text.Entries.Where(entry => entry.Key == key).ToList();
        if (matches.Count == 0)
        {
            string trimmedEnd = text.Text.TrimEnd();
            string separator = trimmedEnd.Length == 0 || trimmedEnd.EndsWith(';') ? string.Empty : ";";
            result = text.Text + separator + pair;
        }
        else
        {
            // The builder's form of "k=value": the part after the two characters of "k=" is the raw value.
            var valuePart = new StringBuilder();
            DbConnectionStringBuilder.AppendKeyValuePair(valuePart, "k", value);
            edits.Add((matches[^1].ValueSpan, valuePart.ToString().Substring(2)));
            foreach (ConnectionStringEntry earlier in matches.Take(matches.Count - 1))
            {
                int start = earlier.KeywordSpan.Start;
                edits.Add((new TextSpan(start, earlier.PairEnd + 1 - start), string.Empty));
            }

            result = ConnectionStringText.ReplaceSpans(text.Text, edits);
        }

        DbConnectionStringBuilder? rebuilt = TryParse(result);
        if (rebuilt is null || !string.Equals(Value(rebuilt, key), value, StringComparison.Ordinal))
        {
            throw new DbxException("the connection string could not be rebuilt");
        }

        var keysBefore = original.Keys.Cast<string>().Where(k => k != key).ToHashSet(StringComparer.Ordinal);
        var keysAfter = rebuilt.Keys.Cast<string>().Where(k => k != key).ToHashSet(StringComparer.Ordinal);
        if (!keysBefore.SetEquals(keysAfter))
        {
            throw new DbxException("the connection string could not be rebuilt");
        }

        foreach (string other in keysBefore)
        {
            if (!string.Equals(Value(original, other), Value(rebuilt, other), StringComparison.Ordinal))
            {
                throw new DbxException("the connection string could not be rebuilt");
            }
        }

        return result;
    }

    /// <summary>
    /// The text with the hidden value of each sensitive pair replaced by <see cref="Hidden"/>. Every other character is kept.
    /// </summary>
    private static string MaskText(ProviderInfo? provider, ConnectionStringText text)
    {
        var edits = new List<(TextSpan Span, string Text)>();
        foreach (ConnectionStringEntry entry in text.Entries)
        {
            if (IsHiddenValue(provider, entry.Key, entry.Value))
            {
                edits.Add((entry.ValueSpan, Hidden));
            }
        }

        return ConnectionStringText.ReplaceSpans(text.Text, edits);
    }

    /// <summary>
    /// True when the masked text reads back through the builder as expected: the same keys, a hidden value for each sensitive pair
    /// that was hidden, and the original value for every other key.
    /// </summary>
    private static bool ReadsAsMasked(ProviderInfo? provider, DbConnectionStringBuilder original, string masked)
    {
        DbConnectionStringBuilder? after = TryParse(masked);
        if (after is null)
        {
            return false;
        }

        var keys = original.Keys.Cast<string>().ToHashSet(StringComparer.Ordinal);
        if (!keys.SetEquals(after.Keys.Cast<string>()))
        {
            return false;
        }

        foreach (string key in keys)
        {
            string value = Value(original, key);
            string expected = IsHiddenValue(provider, key, value) ? Hidden : value;
            if (!string.Equals(Value(after, key), expected, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The builder-based rebuild, used when the text cannot be kept as written. Same hiding, rebuilt keywords and quoting.</summary>
    private static string RebuildMasked(ProviderInfo? provider, DbConnectionStringBuilder builder)
    {
        foreach (string key in builder.Keys.Cast<string>().ToList())
        {
            if (IsHiddenValue(provider, key, Value(builder, key)))
            {
                builder[key] = Hidden;
            }
        }

        return builder.ConnectionString;
    }

    /// <summary>True when a value is hidden: a sensitive keyword whose value is not empty and not exactly one placeholder.</summary>
    private static bool IsHiddenValue(ProviderInfo? provider, string key, string value) =>
        value.Length > 0 && IsSensitiveKeyword(provider, key) && !AwsSecretPlaceholders.IsSinglePlaceholder(value);

    /// <summary>
    /// True when the keyword is a password keyword of the provider, or a name that looks sensitive: it contains <c>password</c>,
    /// <c>secret</c> or <c>token</c>, equals <c>pwd</c> or <c>pass</c>, or contains both <c>access</c> and <c>key</c>. The
    /// keyword is compared ignoring case and surrounding spaces; the name rule is SheetKraft's.
    /// </summary>
    /// <param name="provider">The provider whose password keywords apply, or null.</param>
    /// <param name="keyword">The keyword as written in the connection string.</param>
    public static bool IsSensitiveKeyword(ProviderInfo? provider, string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);
        string name = keyword.Trim();

        if (provider is not null && provider.PasswordKeywords.Any(password => string.Equals(password, name, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return name.Contains("password", StringComparison.OrdinalIgnoreCase)
            || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || name.Contains("token", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "pwd", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "pass", StringComparison.OrdinalIgnoreCase)
            || (name.Contains("key", StringComparison.OrdinalIgnoreCase) && name.Contains("access", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The sensitive keywords whose value is plain text: a value that is not empty and is not exactly one secret placeholder. The
    /// configuration check warns about them. Names only, never values.
    /// </summary>
    /// <param name="provider">The provider whose password keywords apply, or null.</param>
    /// <param name="connectionString">The connection string. A string that does not parse has none.</param>
    /// <returns>The keywords, in the order the string gives them.</returns>
    public static IReadOnlyList<string> PlainTextPasswordKeywords(ProviderInfo? provider, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        DbConnectionStringBuilder? builder = TryParse(connectionString);
        if (builder is null)
        {
            return [];
        }

        var keywords = new List<string>();
        foreach (string key in builder.Keys.Cast<string>())
        {
            if (!IsSensitiveKeyword(provider, key))
            {
                continue;
            }

            string value = Value(builder, key);
            if (value.Length > 0 && !AwsSecretPlaceholders.IsSinglePlaceholder(value))
            {
                keywords.Add(key);
            }
        }

        return keywords;
    }

    /// <summary>
    /// Parses the string with the generic builder, which every provider's string passes through in dbx. Null when it does not parse.
    /// The builder's message is not kept: it can name a keyword, and the string is never put in a message.
    /// </summary>
    internal static DbConnectionStringBuilder? TryParse(string connectionString)
    {
        try
        {
            return new DbConnectionStringBuilder { ConnectionString = connectionString };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string Value(DbConnectionStringBuilder builder, string key) =>
        builder.TryGetValue(key, out object? value) ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
}
