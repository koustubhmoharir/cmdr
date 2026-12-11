using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The connection dialog's OK logic: the string that is stored for an add, an unchanged edit (exactly the stored text), an edit with a typed
/// password or a secret reference, a hidden password kept, the keyword the string already uses, invalid references, and the plain-text check
/// the save asks about. Each expected string is written out here, not read from the code under test.
/// </summary>
public sealed class ConnectionDraftTests
{
    private const string PostgresStored = "Host=postgres;Database=sk;Password=S3cr3t-Value";

    [Fact]
    public void An_add_without_a_password_stores_the_edited_string()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db;Database=x", PasswordMode.Password, string.Empty);

        Assert.Equal("Host=db;Database=x", draft.ConnectionString);
        Assert.Null(draft.Error);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_add_with_a_typed_password_appends_it_under_the_first_password_keyword_and_is_plain_text()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db;Database=x", PasswordMode.Password, "S3cr3t");

        Assert.Equal("Host=db;Database=x;Password=S3cr3t", draft.ConnectionString);
        Assert.True(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_add_with_a_secret_reference_stores_the_placeholder_and_is_not_plain_text()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db", PasswordMode.SecretReference, "dev/db#password");

        Assert.Equal("Host=db;Password=${aws-secret:dev/db#password}", draft.ConnectionString);
        Assert.Null(draft.Error);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_unchanged_edit_stores_the_stored_string_exactly()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, PostgresStored);
        Assert.Equal("Host=postgres;Database=sk;Password=********", masked);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, PostgresStored, masked, PasswordMode.Password, string.Empty);

        Assert.Equal(PostgresStored, draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_edit_that_keeps_the_hidden_password_keeps_the_stored_raw_value_with_its_quotes()
    {
        const string stored = "Host=postgres;Password=\"S3;cr3t\";Database=sk";
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, stored);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, stored, masked, PasswordMode.Password, string.Empty);

        Assert.Equal(stored, draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_edit_with_a_new_typed_password_replaces_the_hidden_value_and_is_plain_text()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, PostgresStored);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, PostgresStored, masked, PasswordMode.Password, "Newer-Pw");

        Assert.Equal("Host=postgres;Database=sk;Password=Newer-Pw", draft.ConnectionString);
        Assert.True(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_edit_with_a_secret_reference_replaces_the_password_with_the_placeholder_and_is_not_plain_text()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, PostgresStored);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, PostgresStored, masked, PasswordMode.SecretReference, "dev/db#password");

        Assert.Equal("Host=postgres;Database=sk;Password=${aws-secret:dev/db#password}", draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void A_typed_password_uses_the_keyword_the_string_already_uses_for_the_password()
    {
        const string stored = "Server=sql;PWD=old";
        string masked = ConnectionStringMask.Mask(KnownProviders.SqlServer, stored);
        Assert.Equal("Server=sql;PWD=********", masked);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, stored, masked, PasswordMode.Password, "new");

        Assert.Equal("Server=sql;PWD=new", draft.ConnectionString);
        Assert.True(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_edit_to_another_provider_keeps_the_stored_string_when_the_password_is_unchanged()
    {
        // The masked text is the SQL Server one, so the stored string is read with the provider the dialog chose.
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, "Server=sql;Password=S3cr3t", "Server=sql;Password=********", PasswordMode.Password, string.Empty);

        Assert.Equal("Server=sql;Password=S3cr3t", draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void A_secret_reference_with_an_empty_key_is_an_error_and_stores_nothing()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db", PasswordMode.SecretReference, "dev/db#");

        Assert.Null(draft.ConnectionString);
        Assert.NotNull(draft.Error);
    }

    [Fact]
    public void A_secret_reference_with_spaces_around_its_name_is_an_error()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db", PasswordMode.SecretReference, " dev/db ");

        Assert.Null(draft.ConnectionString);
        Assert.NotNull(draft.Error);
    }

    [Fact]
    public void A_secret_reference_that_is_not_one_placeholder_is_an_error()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db", PasswordMode.SecretReference, "a}${aws-secret:b");

        Assert.Null(draft.ConnectionString);
        Assert.NotNull(draft.Error);
    }

    [Fact]
    public void A_hidden_password_with_nothing_stored_is_an_error_that_holds_no_secret()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, "Host=db", "Host=db;Password=********", PasswordMode.Password, string.Empty);

        Assert.Null(draft.ConnectionString);
        Assert.NotNull(draft.Error);
    }

    [Fact]
    public void An_empty_connection_string_is_an_error()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "  ", PasswordMode.Password, string.Empty);

        Assert.Null(draft.ConnectionString);
        Assert.Equal("The connection string is empty.", draft.Error);
    }

    [Fact]
    public void A_plain_text_password_that_is_unchanged_is_not_new()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, PostgresStored, PostgresStored, PasswordMode.Password, string.Empty);

        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void A_plain_text_password_replacing_a_secret_reference_is_new()
    {
        const string stored = "Host=postgres;Password=${aws-secret:dev/db}";
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, stored);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, stored, masked, PasswordMode.Password, "Typed-1");

        Assert.Equal("Host=postgres;Password=Typed-1", draft.ConnectionString);
        Assert.True(draft.NewPlainTextPassword);
    }

    [Fact]
    public void An_edit_that_changes_only_the_name_or_other_text_is_not_a_new_plain_text_password()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, PostgresStored);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, PostgresStored, masked.Replace("sk", "sk2", StringComparison.Ordinal), PasswordMode.Password, string.Empty);

        Assert.Equal("Host=postgres;Database=sk2;Password=S3cr3t-Value", draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Theory]
    [InlineData("", "The connection name is empty.")]
    [InlineData("a\tb", "The connection name has a control character.")]
    public void A_bad_name_is_reported_with_its_problem(string name, string expected)
    {
        Assert.Equal(expected, ConnectionDraft.NameError(name));
    }

    [Fact]
    public void A_usable_name_has_no_problem()
    {
        Assert.Null(ConnectionDraft.NameError("sk-dev"));
    }

    [Fact]
    public void A_password_pair_is_taken_out_and_its_value_is_the_password()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.SqlServer, "Server=sql;Database=x;Password=S3cr3t");

        Assert.Equal("Server=sql;Database=x", taken.Text);
        Assert.Equal("S3cr3t", taken.Password);
        Assert.Equal("Password", taken.Keyword);
    }

    [Fact]
    public void A_keyword_matches_ignoring_case_and_the_other_pairs_stay_as_written()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.PostgreSql, "Host=\"a;b\";PWD=abc;Database=x");

        Assert.Equal("Host=\"a;b\";Database=x", taken.Text);
        Assert.Equal("abc", taken.Password);
        Assert.Equal("PWD", taken.Keyword);
        Assert.Equal("Host=db", ExtractedText(KnownProviders.PostgreSql, "Host=db;PASSWORD=abc"));
    }

    [Fact]
    public void Every_password_pair_is_removed_and_the_last_value_is_the_password()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.SqlServer, "Server=sql;Password=first;Database=x;PWD=last");

        Assert.Equal("Server=sql;Database=x", taken.Text);
        Assert.Equal("last", taken.Password);
        Assert.Equal("PWD", taken.Keyword);
    }

    [Theory]
    [InlineData("Password=abc;Server=sql", "Server=sql")]
    [InlineData("Server=sql;Password=abc", "Server=sql")]
    [InlineData("Server=sql; Password=abc;Database=x", "Server=sql; Database=x")]
    public void The_pair_goes_with_its_separator_wherever_it_is(string text, string expected)
    {
        Assert.Equal(expected, ExtractedText(KnownProviders.SqlServer, text));
    }

    [Fact]
    public void A_masked_password_extracts_nothing_so_the_masked_text_is_kept()
    {
        Assert.Null(ConnectionDraft.ExtractPassword(KnownProviders.SqlServer, "Server=sql;Password=********"));
        Assert.Null(ConnectionDraft.ExtractPassword(KnownProviders.SqlServer, "Server=sql;Password=first;PWD=********"));
    }

    [Fact]
    public void A_text_that_does_not_parse_extracts_nothing()
    {
        Assert.Null(ConnectionDraft.ExtractPassword(KnownProviders.SqlServer, "Server=sql\u0001;Password=abc"));
    }

    [Fact]
    public void A_text_without_a_password_keyword_extracts_nothing()
    {
        Assert.Null(ConnectionDraft.ExtractPassword(KnownProviders.SqlServer, "Server=sql;Database=x"));
    }

    [Fact]
    public void A_secret_placeholder_is_taken_out_as_the_password()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.PostgreSql, "Host=db;Password=${aws-secret:dev/db#password}");

        Assert.Equal("Host=db", taken.Text);
        Assert.Equal("${aws-secret:dev/db#password}", taken.Password);
        Assert.Equal("Password", taken.Keyword);
    }

    [Fact]
    public void An_empty_password_pair_is_removed_and_gives_no_password()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.SqlServer, "Server=sql;Password=;Database=x");

        Assert.Equal("Server=sql;Database=x", taken.Text);
        Assert.Null(taken.Password);
        Assert.Null(taken.Keyword);
    }

    [Fact]
    public void A_pasted_password_is_written_back_under_its_keyword_when_the_string_has_no_password_keyword()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.SqlServer, "Server=sql;PWD=abc");

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, null, taken.Text, PasswordMode.Password, taken.Password!, taken.Keyword);

        Assert.Equal("Server=sql;PWD=abc", draft.ConnectionString);
        Assert.True(draft.NewPlainTextPassword);
    }

    [Fact]
    public void Without_a_remembered_keyword_the_password_is_written_under_the_provider_first_keyword()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, null, "Server=sql", PasswordMode.Password, "abc");

        Assert.Equal("Server=sql;Password=abc", draft.ConnectionString);
    }

    [Fact]
    public void A_remembered_keyword_the_provider_does_not_have_falls_back_to_the_provider_first_keyword()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, null, "Server=sql", PasswordMode.Password, "abc", "Token");

        Assert.Equal("Server=sql;Password=abc", draft.ConnectionString);
    }

    [Fact]
    public void A_string_that_still_has_a_password_keyword_keeps_its_own_keyword_over_the_remembered_one()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, null, "Server=sql;PWD=old", PasswordMode.Password, "new", "Password");

        Assert.Equal("Server=sql;PWD=new", draft.ConnectionString);
    }

    [Fact]
    public void A_pasted_secret_reference_is_written_back_as_the_placeholder_under_its_keyword()
    {
        (string Text, string? Password, string? Keyword) taken = Extracted(KnownProviders.PostgreSql, "Host=db;Password=${aws-secret:dev/db#password}");

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, taken.Text, PasswordMode.SecretReference, "dev/db#password", taken.Keyword);

        Assert.Equal("Host=db;Password=${aws-secret:dev/db#password}", draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
    }

    [Fact]
    public void Without_save_a_typed_password_is_not_written_and_is_held_for_the_session()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, null, "Server=sql;Database=g", PasswordMode.Password, "Typed-1", null, savePassword: false);

        Assert.Equal("Server=sql;Database=g", draft.ConnectionString);
        Assert.Null(draft.Error);
        Assert.False(draft.NewPlainTextPassword);
        Assert.Equal("Typed-1", draft.SessionPassword?.Value);
        Assert.DoesNotContain("Typed-1", draft.ConnectionString, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_save_a_stored_plain_password_left_masked_is_taken_out_of_the_string()
    {
        string masked = ConnectionStringMask.Mask(KnownProviders.PostgreSql, PostgresStored);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, PostgresStored, masked, PasswordMode.Password, string.Empty, null, savePassword: false);

        Assert.Equal("Host=postgres;Database=sk", draft.ConnectionString);
        Assert.False(draft.NewPlainTextPassword);
        Assert.Null(draft.SessionPassword);
    }

    [Fact]
    public void Without_save_a_stored_secret_placeholder_is_taken_out_of_the_string()
    {
        const string stored = "Host=postgres;Database=sk;Password=${aws-secret:dev/db#password}";

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, stored, stored, PasswordMode.Password, string.Empty, null, savePassword: false);

        Assert.Equal("Host=postgres;Database=sk", draft.ConnectionString);
        Assert.Null(draft.SessionPassword);
    }

    [Fact]
    public void Without_save_the_synonym_keyword_PWD_is_taken_out_of_the_string_too()
    {
        const string stored = "Server=sql;PWD=old;Database=x";
        string masked = ConnectionStringMask.Mask(KnownProviders.SqlServer, stored);
        Assert.Equal("Server=sql;PWD=********;Database=x", masked);

        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, stored, masked, PasswordMode.Password, string.Empty, null, savePassword: false);

        Assert.Equal("Server=sql;Database=x", draft.ConnectionString);
        Assert.Null(draft.SessionPassword);
    }

    [Fact]
    public void Without_save_and_no_password_typed_or_stored_the_string_is_unchanged_and_nothing_is_held()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db;Database=x", PasswordMode.Password, string.Empty, null, savePassword: false);

        Assert.Equal("Host=db;Database=x", draft.ConnectionString);
        Assert.Null(draft.Error);
        Assert.Null(draft.SessionPassword);
    }

    [Fact]
    public void Without_save_a_string_that_is_only_its_password_is_an_empty_connection_string()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.SqlServer, null, "Password=abc", PasswordMode.Password, string.Empty, null, savePassword: false);

        Assert.Null(draft.ConnectionString);
        Assert.Equal("The connection string is empty.", draft.Error);
    }

    [Fact]
    public void Without_save_in_secret_reference_mode_the_reference_is_still_written_and_nothing_is_held()
    {
        DraftResult draft = ConnectionDraft.Compute(KnownProviders.PostgreSql, null, "Host=db", PasswordMode.SecretReference, "dev/db#password", null, savePassword: false);

        Assert.Equal("Host=db;Password=${aws-secret:dev/db#password}", draft.ConnectionString);
        Assert.Null(draft.Error);
        Assert.Null(draft.SessionPassword);
    }

    [Theory]
    [InlineData("Server=sql;Database=x;User ID=sa;Password=abc", true)]
    [InlineData("Server=sql;Password=${aws-secret:dev/db}", true)]
    [InlineData("Server=sql;Password=", false)]
    [InlineData("Server=sql;Database=x", false)]
    public void A_stored_string_gives_a_password_when_a_password_keyword_has_a_value(string stored, bool expected)
    {
        Assert.Equal(expected, ConnectionDraft.HasStoredPassword(KnownProviders.SqlServer, stored));
    }

    // The extraction of a text, which must extract something.
    private static (string Text, string? Password, string? Keyword) Extracted(ProviderInfo provider, string text)
    {
        var taken = ConnectionDraft.ExtractPassword(provider, text);
        Assert.NotNull(taken);
        return taken.Value;
    }

    // The text left by an extraction of a text, which must extract something.
    private static string ExtractedText(ProviderInfo provider, string text) => Extracted(provider, text).Text;
}
