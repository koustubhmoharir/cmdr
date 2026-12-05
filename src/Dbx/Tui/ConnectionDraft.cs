using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;

namespace Dbx.Tui;

/// <summary>How the password field of the connection dialog is read: a typed password, or a reference to a secret.</summary>
internal enum PasswordMode
{
    /// <summary>The typed text is the password; it is written into the connection string.</summary>
    Password,

    /// <summary>The typed text names a secret (<c>name or ARN</c>, optionally <c>#key</c>); it is written as <c>${aws-secret:…}</c>.</summary>
    SecretReference,
}

/// <summary>
/// What the dialog computes from its fields: the connection string to store, or the problem with the fields; and whether the string stores a
/// plain-text password that is new or changed, which the save asks about.
/// </summary>
/// <param name="ConnectionString">The connection string to store, or <c>null</c> when the fields are wrong.</param>
/// <param name="Error">The problem, or <c>null</c>. Never holds a connection string or a password.</param>
/// <param name="NewPlainTextPassword">Whether a password of the string is in plain text and differs from the stored string.</param>
internal sealed record DraftResult(string? ConnectionString, string? Error, bool NewPlainTextPassword);

/// <summary>
/// The OK logic of the connection dialog, without Terminal.Gui. For an edit the stored string is kept through
/// <see cref="ConnectionStringMask.Unmask"/>, so a hidden password stays as it is; a typed password or a secret reference is set with
/// <see cref="ConnectionStringMask.WithValue"/> under the keyword the string already uses for the provider's password (or the provider's first
/// password keyword). An empty password field keeps the password. Pure: no file, no secret is resolved.
/// </summary>
internal static class ConnectionDraft
{
    /// <summary>
    /// The problem with a connection name, or <c>null</c> when it is usable. The same rules as the configuration editor's, so that the dialog
    /// reports them before a save.
    /// </summary>
    /// <param name="name">The name as typed.</param>
    public static string? NameError(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0)
        {
            return "The connection name is empty.";
        }

        return name.Any(char.IsControl) ? "The connection name has a control character." : null;
    }

    /// <summary>
    /// Computes the connection string and the flags for the fields of the dialog.
    /// </summary>
    /// <param name="provider">The provider chosen in the dialog.</param>
    /// <param name="stored">The connection string as stored, or <c>null</c> for an add.</param>
    /// <param name="edited">The connection string field as the user left it (the masked text for an edit).</param>
    /// <param name="mode">How the password field is read.</param>
    /// <param name="password">The password field: a password, a secret reference, or empty for no change.</param>
    /// <returns>The result. A problem is reported in <see cref="DraftResult.Error"/>; nothing is saved.</returns>
    public static DraftResult Compute(ProviderInfo provider, string? stored, string edited, PasswordMode mode, string password)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(edited);
        ArgumentNullException.ThrowIfNull(password);
        try
        {
            string text = stored is null ? edited : ConnectionStringMask.Unmask(provider, stored, edited);
            if (text.Trim().Length == 0)
            {
                return new DraftResult(null, "The connection string is empty.", false);
            }

            if (password.Length > 0)
            {
                string value = mode == PasswordMode.Password ? password : SecretPlaceholder(password);
                text = ConnectionStringMask.WithValue(text, PasswordKeyword(provider, text), value);
            }

            return new DraftResult(text, null, HasNewPlainText(provider, stored, text));
        }
        catch (DbxException ex)
        {
            return new DraftResult(null, ex.Message, false);
        }
    }

    /// <summary>The placeholder for a secret reference, checked as the configuration check checks a placeholder.</summary>
    /// <param name="reference">The secret's name or ARN, optionally with <c>#key</c>.</param>
    /// <exception cref="DbxException">The reference is not one valid placeholder.</exception>
    internal static string SecretPlaceholder(string reference)
    {
        string placeholder = "${aws-secret:" + reference + "}";
        AwsSecretPlaceholders.Validate(placeholder, "the secret reference");
        if (!AwsSecretPlaceholders.IsSinglePlaceholder(placeholder))
        {
            throw new DbxException("the secret reference must be one secret name or ARN, with an optional #key");
        }

        return placeholder;
    }

    // The keyword the string already uses for the provider's password (the first such entry, as written), else the provider's first one.
    private static string PasswordKeyword(ProviderInfo provider, string text)
    {
        ConnectionStringText? parsed = ConnectionStringText.TryParse(text);
        if (parsed is not null)
        {
            foreach (ConnectionStringEntry entry in parsed.Entries)
            {
                if (provider.PasswordKeywords.Any(keyword => string.Equals(keyword.Trim(), entry.Keyword.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    return entry.Keyword;
                }
            }
        }

        return provider.PasswordKeywords[0];
    }

    // True when a sensitive keyword holds plain text in the new string and its value differs from the stored one (or the string is new).
    private static bool HasNewPlainText(ProviderInfo provider, string? stored, string text)
    {
        foreach (string key in ConnectionStringMask.PlainTextPasswordKeywords(provider, text))
        {
            string? before = stored is null ? null : ValueOf(stored, key);
            if (!string.Equals(before, ValueOf(text, key), StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // The value of a key as the builder reads it, or null when the text does not read or the key is absent.
    private static string? ValueOf(string text, string key) => ConnectionStringText.TryParse(text)?.Last(key)?.Value;
}
