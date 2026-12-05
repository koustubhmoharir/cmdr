using System.Data.Common;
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
    /// Returns the connection string with its sensitive values hidden. The result is the generic builder's rebuilt string, so
    /// its keywords and quoting may differ from the original, but its values do not, apart from the hidden ones.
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

        foreach (string key in builder.Keys.Cast<string>().ToList())
        {
            if (!IsSensitiveKeyword(provider, key))
            {
                continue;
            }

            string value = Value(builder, key);
            if (value.Length == 0 || AwsSecretPlaceholders.IsSinglePlaceholder(value))
            {
                continue;
            }

            builder[key] = Hidden;
        }

        return builder.ConnectionString;
    }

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
