using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Dbx.Core.Tests.Providers;

/// <summary>
/// The known providers and their password keywords. The keyword lists are checked against the real builders of the provider
/// packages the test project references: each listed keyword must set the builder's Password property.
/// </summary>
public class KnownProvidersTests
{
    [Fact]
    public void SQL_Server_is_Microsoft_Data_SqlClient_with_the_SQL_Server_dialect()
    {
        Assert.Equal("Microsoft.Data.SqlClient", KnownProviders.SqlServer.InvariantName);
        Assert.Equal("SQL Server", KnownProviders.SqlServer.DisplayName);
        Assert.Same(SqlServerDialect.Instance, KnownProviders.SqlServer.Dialect);
        Assert.Equal(new[] { "Password", "PWD" }, KnownProviders.SqlServer.PasswordKeywords);
    }

    [Fact]
    public void PostgreSQL_is_Npgsql_with_the_PostgreSQL_dialect()
    {
        Assert.Equal("Npgsql", KnownProviders.PostgreSql.InvariantName);
        Assert.Equal("PostgreSQL", KnownProviders.PostgreSql.DisplayName);
        Assert.Same(PostgresDialect.Instance, KnownProviders.PostgreSql.Dialect);
        Assert.Equal(new[] { "Password", "PWD" }, KnownProviders.PostgreSql.PasswordKeywords);
    }

    [Fact]
    public void All_lists_known_providers_in_order()
    {
        Assert.Equal(new[] { KnownProviders.SqlServer, KnownProviders.PostgreSql, KnownProviders.Oracle }, KnownProviders.All);
    }

    [Theory]
    [InlineData("Microsoft.Data.SqlClient", "Microsoft.Data.SqlClient")]
    [InlineData("microsoft.data.sqlclient", "Microsoft.Data.SqlClient")]
    [InlineData("oracle.manageddataaccess.client", "Oracle.ManagedDataAccess.Client")]
    [InlineData("NPGSQL", "Npgsql")]
    [InlineData("npgsql", "Npgsql")]
    public void Find_matches_the_invariant_name_ignoring_case(string name, string expected)
    {
        Assert.Equal(expected, KnownProviders.Find(name)!.InvariantName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" Npgsql")]
    [InlineData("Npgsql ")]
    [InlineData("System.Data.SqlClient")]
    public void Find_is_null_for_an_unknown_name(string name)
    {
        Assert.Null(KnownProviders.Find(name));
    }

    [Fact]
    public void Every_PostgreSQL_password_keyword_sets_the_Npgsql_builder_Password()
    {
        foreach (string keyword in KnownProviders.PostgreSql.PasswordKeywords)
        {
            var builder = new NpgsqlConnectionStringBuilder { ConnectionString = $"Host=db;{keyword}=s3cret-value" };

            Assert.Equal("s3cret-value", builder.Password);
        }
    }

    [Fact]
    public void Every_SQL_Server_password_keyword_sets_the_SqlClient_builder_Password()
    {
        foreach (string keyword in KnownProviders.SqlServer.PasswordKeywords)
        {
            var builder = new SqlConnectionStringBuilder { ConnectionString = $"Server=db;{keyword}=s3cret-value" };

            Assert.Equal("s3cret-value", builder.Password);
        }
    }

    // The synonyms the builders really have, found by setting each candidate on the builder and reading Password back. The
    // candidates are the keywords the providers' documentation and assemblies use for a password, and the names that users type.
    // A candidate that the builder does not map to Password must not be listed as a password keyword.
    [Fact]
    public void Npgsql_maps_Password_and_its_synonym_PWD_to_the_Password_property_among_the_candidates()
    {
        string[] candidates = ["Password", "PASSWORD", "Pwd", "PWD", "Passwd", "Pass", "PGPASSWORD", "Passfile"];

        string[] mapped = candidates
            .Where(candidate => SetsPassword(candidate, "Host=db;{0}=s3cret-value", isNpgsql: true))
            .ToArray();

        // Keywords ignore case, so every spelling of Password and of PWD maps; the list holds each name once, in any case.
        Assert.Equal(new[] { "Password", "PASSWORD", "Pwd", "PWD" }, mapped);
        Assert.Equal(
            new[] { "PASSWORD", "PWD" },
            mapped.Select(keyword => keyword.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(
            new[] { "PASSWORD", "PWD" },
            KnownProviders.PostgreSql.PasswordKeywords.Select(keyword => keyword.ToUpperInvariant()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SqlClient_maps_Password_and_its_synonym_PWD_to_the_Password_property_among_the_candidates()
    {
        string[] candidates = ["Password", "PWD", "Pwd", "Passwd", "Pass"];

        string[] mapped = candidates
            .Where(candidate => SetsPassword(candidate, "Server=db;{0}=s3cret-value", isNpgsql: false))
            .ToArray();

        Assert.Equal(new[] { "Password", "PWD", "Pwd" }, mapped);
    }

    // True when setting the keyword on the builder sets its Password property to the test value. A keyword the builder refuses
    // counts as not setting it.
    private static bool SetsPassword(string keyword, string connectionStringFormat, bool isNpgsql)
    {
        string text = string.Format(System.Globalization.CultureInfo.InvariantCulture, connectionStringFormat, keyword);
        if (isNpgsql)
        {
            try
            {
                return new NpgsqlConnectionStringBuilder { ConnectionString = text }.Password == "s3cret-value";
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        try
        {
            return new SqlConnectionStringBuilder { ConnectionString = text }.Password == "s3cret-value";
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
