using System.Data.Common;
using System.Globalization;
using System.Text;
using Dbx.Core.Providers;
using Microsoft.Data.SqlClient;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace Dbx.Core.Connections;

/// <summary>
/// The answer of <see cref="PasswordRequirement.Check"/> when a connection needs a password that its string does not give.
/// </summary>
/// <param name="Login">The login name the connection string gives, for showing in the prompt; null when it gives none.</param>
public sealed record PasswordNeed(string? Login);

/// <summary>
/// Decides, from a stored connection string alone, whether a connection needs a password to be asked for before it is opened. The
/// decision is static: no connection is tried, and no server is contacted. A connection saved without its password is opened only
/// after the user types one.
/// </summary>
/// <remarks>
/// The string may hold secret placeholders such as <c>${aws-secret:...}</c>. A placeholder in a password keyword counts as a password
/// that is given. A string the provider's builder cannot read is not asked about, because opening it reports the error. No result,
/// exception or message contains the password or the connection string.
/// </remarks>
public static class PasswordRequirement
{
    /// <summary>
    /// Says whether the connection needs a password to be asked for. SQL Server needs one for a SQL or Active Directory password
    /// login with a user id that the string gives no password for. PostgreSQL needs one for a password login with no integrated
    /// security, no client certificate, no <c>PGPASSWORD</c> and no matching entry in the pgpass file. Oracle prompts for named users except external authentication (<c>/</c>).
    /// </summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <param name="connectionString">The stored connection string, which may hold secret placeholders.</param>
    /// <param name="sources">Where the environment variables, the pgpass file and the default user come from; null uses the real machine.
    /// Tests pass fakes.</param>
    /// <returns>Null when no password must be asked for; otherwise the need, with the login the string gives.</returns>
    public static PasswordNeed? Check(ProviderInfo provider, string connectionString, PasswordSources? sources = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(connectionString);
        sources ??= PasswordSources.Machine;

        DbConnectionStringBuilder? builder = provider.Factory.CreateConnectionStringBuilder();
        if (builder is null)
        {
            return null;
        }

        try
        {
            builder.ConnectionString = connectionString;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            // The open reports a string that does not parse, so there is nothing to ask for here.
            return null;
        }

        foreach (string keyword in provider.PasswordKeywords)
        {
            if (builder.TryGetValue(keyword, out object? value) && !string.IsNullOrEmpty(value?.ToString()))
            {
                return null;
            }
        }

        if (builder is OracleConnectionStringBuilder oracle && !string.IsNullOrEmpty(oracle.UserID) && oracle.UserID != "/")
        {
            return new PasswordNeed(oracle.UserID);
        }

        if (string.Equals(provider.InvariantName, KnownProviders.SqlServer.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return builder is SqlConnectionStringBuilder sql ? CheckSqlServer(sql) : null;
        }

        if (string.Equals(provider.InvariantName, KnownProviders.PostgreSql.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return builder is NpgsqlConnectionStringBuilder pg ? CheckPostgreSql(pg, sources) : null;
        }

        return null;
    }

    // SQL Server: a SQL or Active Directory password login with a user id. Integrated security with no authentication keyword is a
    // Windows login and needs no password; the other integrated-security combinations are invalid and are not asked about.
    private static PasswordNeed? CheckSqlServer(SqlConnectionStringBuilder builder)
    {
        if (string.IsNullOrEmpty(builder.UserID))
        {
            return null;
        }

        bool needed = builder.Authentication switch
        {
            SqlAuthenticationMethod.NotSpecified => !builder.IntegratedSecurity,
            SqlAuthenticationMethod.SqlPassword => true,
            SqlAuthenticationMethod.ActiveDirectoryPassword => true,
            SqlAuthenticationMethod.ActiveDirectoryServicePrincipal => true,
            _ => false,
        };

        return needed ? new PasswordNeed(builder.UserID) : null;
    }

    // PostgreSQL: a password login that no other source answers for. The sources are, in order, a client certificate, PGPASSWORD, and
    // the pgpass file, which is checked last because it reads a file. Npgsql 10 has no integrated-security keyword: its builder rejects
    // one as an unknown keyword, so such a string never reaches this check.
    private static PasswordNeed? CheckPostgreSql(NpgsqlConnectionStringBuilder builder, PasswordSources sources)
    {
        if (!string.IsNullOrEmpty(builder.SslCertificate))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(sources.GetEnvironmentVariable("PGPASSWORD")))
        {
            return null;
        }

        string login = FirstNonEmpty(builder.Username, sources.GetEnvironmentVariable("PGUSER")) ?? sources.DefaultUser;
        if (HasPgPassEntry(builder, login, sources))
        {
            return null;
        }

        return new PasswordNeed(login);
    }

    // True when the pgpass file has a line for this host, port, database and user. The file is the one the Passfile keyword names,
    // else PGPASSFILE, else the default. A missing or unreadable file has no entries.
    private static bool HasPgPassEntry(NpgsqlConnectionStringBuilder builder, string login, PasswordSources sources)
    {
        string? path = FirstNonEmpty(builder.Passfile, sources.GetEnvironmentVariable("PGPASSFILE")) ?? sources.DefaultPassFile;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        string? text = sources.ReadFile(path);
        if (text is null)
        {
            return false;
        }

        // libpq compares the first host of a list; an empty host means the local machine.
        string host = builder.Host?.Split(',')[0].Trim() ?? string.Empty;
        if (host.Length == 0)
        {
            host = "localhost";
        }

        string port = (builder.Port > 0 ? builder.Port : 5432).ToString(CultureInfo.InvariantCulture);
        string database = string.IsNullOrEmpty(builder.Database) ? login : builder.Database;

        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            List<string> fields = SplitPgPassLine(line);
            if (fields.Count < 5)
            {
                continue;
            }

            if (FieldMatches(fields[0], host) && FieldMatches(fields[1], port)
                && FieldMatches(fields[2], database) && FieldMatches(fields[3], login))
            {
                return true;
            }
        }

        return false;
    }

    // Splits a pgpass line at its unescaped colons. A backslash escapes a colon or another backslash; before any other character it
    // is an ordinary character, as in libpq.
    private static List<string> SplitPgPassLine(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && (line[i + 1] == ':' || line[i + 1] == '\\'))
            {
                field.Append(line[++i]);
            }
            else if (c == ':')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    // A pgpass field matches its value exactly, or anything when it is the wildcard *. The comparison is case-sensitive.
    private static bool FieldMatches(string field, string value) => field == "*" || field == value;

    private static string? FirstNonEmpty(string? first, string? second)
    {
        if (!string.IsNullOrEmpty(first))
        {
            return first;
        }

        return string.IsNullOrEmpty(second) ? null : second;
    }
}

/// <summary>
/// The places <see cref="PasswordRequirement.Check"/> reads from: the environment variables, the text of a file, the default pgpass
/// file and the default user name. The real machine is <see cref="Machine"/>; tests build one from fakes so that they do not depend on
/// the machine they run on.
/// </summary>
public sealed class PasswordSources
{
    /// <summary>Creates a set of sources.</summary>
    /// <param name="getEnvironmentVariable">Returns an environment variable's value, or null when it is not set.</param>
    /// <param name="readFile">Returns a file's text, or null when the file is missing or cannot be read.</param>
    /// <param name="defaultPassFile">The pgpass file used when neither the Passfile keyword nor PGPASSFILE names one; null when there is none.</param>
    /// <param name="defaultUser">The login used when the connection string and PGUSER give none.</param>
    public PasswordSources(
        Func<string, string?> getEnvironmentVariable,
        Func<string, string?> readFile,
        string? defaultPassFile,
        string defaultUser)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(defaultUser);
        GetEnvironmentVariable = getEnvironmentVariable;
        ReadFile = readFile;
        DefaultPassFile = defaultPassFile;
        DefaultUser = defaultUser;
    }

    /// <summary>The real machine: the process environment, the file system, the default pgpass file of the platform and the user name.</summary>
    public static PasswordSources Machine { get; } = new(
        name => Environment.GetEnvironmentVariable(name),
        ReadFileText,
        DefaultPassFilePath(),
        Environment.UserName);

    /// <summary>Returns an environment variable's value, or null when it is not set.</summary>
    public Func<string, string?> GetEnvironmentVariable { get; }

    /// <summary>Returns a file's text, or null when the file is missing or cannot be read.</summary>
    public Func<string, string?> ReadFile { get; }

    /// <summary>The pgpass file used when no other source names one; null when there is none.</summary>
    public string? DefaultPassFile { get; }

    /// <summary>The login used when neither the connection string nor PGUSER gives one.</summary>
    public string DefaultUser { get; }

    // The default pgpass file: %APPDATA%\postgresql\pgpass.conf on Windows, otherwise $HOME/.pgpass.
    private static string? DefaultPassFilePath()
    {
        if (OperatingSystem.IsWindows())
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return appData.Length == 0 ? null : Path.Combine(appData, "postgresql", "pgpass.conf");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length == 0 ? null : Path.Combine(home, ".pgpass");
    }

    // Reads a file's text. Any failure to read it, such as a missing file or no permission, is reported as null.
    private static string? ReadFileText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
