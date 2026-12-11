using System.Text;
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
/// <param name="SessionPassword">The password typed in a password that is not saved (the Save password box is off), held for the session only; null
/// when the password is saved in the string, or when none was typed. It is never written to the file.</param>
internal sealed record DraftResult(string? ConnectionString, string? Error, bool NewPlainTextPassword, SessionPassword? SessionPassword = null);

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
    /// <param name="passwordKeyword">The keyword a password was taken out of the string with (see <see cref="ExtractPassword"/>), or <c>null</c>. Used
    /// for the password when the string has no password keyword; ignored when the provider does not have it.</param>
    /// <param name="savePassword">Whether the password is saved in the string. False (the Save password box is off) takes every password pair out of the
    /// string, and the typed password is kept for the session only in <see cref="DraftResult.SessionPassword"/>. Ignored in
    /// <see cref="PasswordMode.SecretReference"/>, where the reference is always saved.</param>
    /// <returns>The result. A problem is reported in <see cref="DraftResult.Error"/>; nothing is saved.</returns>
    public static DraftResult Compute(
        ProviderInfo provider,
        string? stored,
        string edited,
        PasswordMode mode,
        string password,
        string? passwordKeyword = null,
        bool savePassword = true)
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

            if (mode == PasswordMode.Password && !savePassword)
            {
                return NotSaved(provider, text, password);
            }

            if (password.Length > 0)
            {
                string value = mode == PasswordMode.Password ? password : SecretPlaceholder(password);
                text = ConnectionStringMask.WithValue(text, PasswordKeyword(provider, text, passwordKeyword), value);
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

    /// <summary>
    /// Takes the password out of a connection string that was pasted into the connection string field, or that the field lost the focus with.
    /// Every pair whose keyword is one of the provider's password keywords is removed, and the other pairs stay as written. The password is the
    /// value of the last such pair, which is the one the builder reads. An empty value removes the pair and gives no password.
    /// </summary>
    /// <remarks>
    /// Nothing is extracted when the text does not parse, when there is no password keyword, or when a password keyword holds the hidden value
    /// of a masked password: that value is needed by <see cref="ConnectionStringMask.Unmask"/>, so the text is left alone.
    /// </remarks>
    /// <param name="provider">The provider whose password keywords apply.</param>
    /// <param name="text">The text of the connection string field.</param>
    /// <returns>
    /// The text without the password pairs, the password (or <c>null</c> when its value is empty), and the keyword of the last pair as written
    /// (or <c>null</c> without a password). <c>null</c> when nothing is extracted. Neither the password nor the text is put in a message.
    /// </returns>
    public static (string Text, string? Password, string? Keyword)? ExtractPassword(ProviderInfo provider, string text)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(text);
        ConnectionStringText? parsed = ConnectionStringText.TryParse(text);
        if (parsed is null)
        {
            return null;
        }

        List<ConnectionStringEntry> passwords = PasswordPairs(provider, parsed);
        if (passwords.Count == 0 || passwords.Any(entry => entry.Value == ConnectionStringMask.Hidden))
        {
            return null;
        }

        string? rest = RemovePairs(provider, text, parsed, passwords);
        if (rest is null)
        {
            return null;
        }

        ConnectionStringEntry last = passwords[^1];
        string? password = last.Value.Length == 0 ? null : last.Value;
        return (rest, password, password is null ? null : last.Keyword);
    }

    // The draft of a password that is not saved: every password pair of the text is taken out, whatever its value, and the typed password is
    // kept for the session only. The text must read back without its password pairs, or nothing is saved.
    private static DraftResult NotSaved(ProviderInfo provider, string text, string password)
    {
        const string Problem = "The password could not be taken out of the connection string.";
        ConnectionStringText? parsed = ConnectionStringText.TryParse(text);
        if (parsed is null)
        {
            return new DraftResult(null, Problem, false);
        }

        List<ConnectionStringEntry> passwords = PasswordPairs(provider, parsed);
        string rest = text;
        if (passwords.Count > 0)
        {
            string? taken = RemovePairs(provider, text, parsed, passwords);
            if (taken is null)
            {
                return new DraftResult(null, Problem, false);
            }

            rest = taken;
        }

        if (rest.Trim().Length == 0)
        {
            return new DraftResult(null, "The connection string is empty.", false);
        }

        return new DraftResult(rest, null, false, password.Length > 0 ? new SessionPassword(password) : null);
    }

    // The pairs of a parsed text whose keyword is one of the provider's password keywords, in the order they are written.
    private static List<ConnectionStringEntry> PasswordPairs(ProviderInfo provider, ConnectionStringText parsed) =>
        parsed.Entries.Where(entry => IsPasswordKeyword(provider, entry.Keyword)).ToList();

    // Takes the given password pairs out of a text and returns what is left. A removed pair goes with the ';' that ends it. The rest must read
    // back as the text's other pairs; otherwise the result is null and the text must be left alone.
    private static string? RemovePairs(ProviderInfo provider, string text, ConnectionStringText parsed, List<ConnectionStringEntry> passwords)
    {
        // The characters are marked rather than cut by span, so that the pairs of a run are removed in one pass.
        var removed = new bool[text.Length];
        foreach (ConnectionStringEntry entry in passwords)
        {
            int end = Math.Min(entry.PairEnd + 1, text.Length);
            for (int i = entry.KeywordSpan.Start; i < end; i++)
            {
                removed[i] = true;
            }
        }

        var kept = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (!removed[i])
            {
                kept.Append(text[i]);
            }
        }

        // The last pair of the text has no ';' of its own, so when it went, the ';' that separated it from the pairs before it is left at the
        // end: that one goes too. The rest must then read back as it was, which is checked below.
        string rest = kept.ToString();
        if (passwords.Any(entry => entry.PairEnd >= text.Length))
        {
            rest = rest.TrimEnd();
            if (rest.EndsWith(';'))
            {
                rest = rest[..^1];
            }
        }

        var before = parsed.Entries.Where(entry => !IsPasswordKeyword(provider, entry.Keyword)).Select(entry => (entry.Key, entry.Value)).ToList();
        var after = ConnectionStringText.TryParse(rest)?.Entries.Select(entry => (entry.Key, entry.Value)).ToList();
        return after is null || !before.SequenceEqual(after) ? null : rest;
    }

    /// <summary>
    /// Whether a stored connection string gives a password: a password keyword with a value, which may be a secret placeholder. The edit dialog
    /// starts its Save password box checked for such a string, and unchecked for one that gives none.
    /// </summary>
    /// <param name="provider">The provider whose password keywords apply.</param>
    /// <param name="stored">The connection string as stored.</param>
    internal static bool HasStoredPassword(ProviderInfo provider, string stored)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(stored);
        ConnectionStringText? parsed = ConnectionStringText.TryParse(stored);
        return parsed is not null && parsed.Entries.Any(entry => IsPasswordKeyword(provider, entry.Keyword) && entry.Value.Length > 0);
    }

    // The keyword the password is written under: the keyword the string already uses for the provider's password (the first such entry, as
    // written); else the keyword the password was taken out with, when the provider has it; else the provider's first one.
    private static string PasswordKeyword(ProviderInfo provider, string text, string? taken)
    {
        ConnectionStringText? parsed = ConnectionStringText.TryParse(text);
        if (parsed is not null)
        {
            foreach (ConnectionStringEntry entry in parsed.Entries)
            {
                if (IsPasswordKeyword(provider, entry.Keyword))
                {
                    return entry.Keyword;
                }
            }
        }

        return taken is not null && IsPasswordKeyword(provider, taken) ? taken : provider.PasswordKeywords[0];
    }

    // True when a keyword of a string is one of the provider's password keywords: compared trimmed and ignoring case.
    private static bool IsPasswordKeyword(ProviderInfo provider, string keyword) =>
        provider.PasswordKeywords.Any(password => string.Equals(password.Trim(), keyword.Trim(), StringComparison.OrdinalIgnoreCase));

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
