using System.ComponentModel;
using System.Data.Common;

namespace Dbx.Core.Secrets;

/// <summary>
/// Expands placeholders in connection strings. Values of the provider's text keywords are expanded one by one, and the
/// string is rebuilt with the provider's builder, so values that contain ';' or quotes are quoted correctly. All placeholders
/// in one string must refer to the same secret, so that the user name and password come from the same version.
/// </summary>
public sealed class AwsConnectionStringSecrets : IConnectionStringSecrets
{
    private readonly AwsSecretResolver resolver;

    private const string ConnectionContext = "The connection string";

    private sealed class State
    {
        public AwsSecretEntry Entry = null!;
        public string VersionId = null!;
    }

    /// <summary>Creates the connection string expander.</summary>
    /// <param name="resolver">The resolver that holds the region, the fetcher and the cache of secrets.</param>
    public AwsConnectionStringSecrets(AwsSecretResolver resolver)
    {
        this.resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A string without a placeholder is returned unchanged with a null state, and AWS is not contacted. A keyword whose
    /// provider type is not text rejects a placeholder before any secret is fetched.
    /// </remarks>
    public string Resolve(string connectionString, DbProviderFactory? factory, CancellationToken cancellationToken, out object? state)
    {
        state = null;
        if (!AwsSecretPlaceholders.MayContainPlaceholder(connectionString))
            return connectionString;
        bool odbc = factory?.GetType().Name == "OdbcFactory";
        var builder = new DbConnectionStringBuilder(odbc) { ConnectionString = connectionString };
        var expansions = new List<(string Key, string Context, List<AwsSecretPart> Parts)>();
        DbConnectionStringBuilder? typedBuilder = null;
        foreach (var key in builder.Keys.Cast<string>())
        {
            if (key.IndexOf(AwsSecretPlaceholders.Prefix, StringComparison.Ordinal) >= 0)
                throw new AwsSecretException($"{ConnectionContext} has an AWS secret placeholder in a keyword: '{key}'. Placeholders are allowed only in values.");
            if (!(builder[key] is string value) || !AwsSecretPlaceholders.MayContainPlaceholder(value))
                continue;

            string context = $"{ConnectionContext} (keyword '{key}')";
            var parts = AwsSecretPlaceholders.Parse(value, context);
            if (parts.Any(part => part.Ref != null))
            {
                typedBuilder ??= factory?.CreateConnectionStringBuilder();
                var property = FindKeywordProperty(typedBuilder, key);
                if (property != null && property.PropertyType != typeof(string))
                    throw new AwsSecretException($"{context} cannot use an AWS secret placeholder: only text settings can.");
            }
            expansions.Add((key, context, parts));
        }

        var snapshot = AwsSecretSnapshot.ForConnection(resolver);
        foreach (var expansion in expansions)
            builder[expansion.Key] = resolver.ExpandText(expansion.Parts, expansion.Context, snapshot, cancellationToken);
        if (snapshot.Used.Count > 1)
            throw new AwsSecretException($"{ConnectionContext} refers to more than one AWS secret ({string.Join(", ", snapshot.Used.Keys.Select(e => "'" + e.SecretId + "'"))}). All placeholders in a connection string must use the same secret, so that the username and password always come from the same version.");
        if (snapshot.Used.Count == 1)
        {
            var used = snapshot.Used.First();
            state = new State { Entry = used.Key, VersionId = used.Value.VersionId };
        }
        return builder.ConnectionString;
    }

    private static PropertyDescriptor? FindKeywordProperty(DbConnectionStringBuilder? builder, string keyword)
    {
        if (builder == null || builder.GetType() == typeof(DbConnectionStringBuilder))
            return null;

        // By type, not instance: the instance type descriptor of older providers' builders (Npgsql 6 and 9) exposes only the
        // base DbConnectionStringBuilder properties.
        var properties = TypeDescriptor.GetProperties(builder.GetType()).Cast<PropertyDescriptor>();
        var property = properties.FirstOrDefault(p => string.Equals(p.DisplayName, keyword, StringComparison.OrdinalIgnoreCase));
        if (property != null)
            return property;

        // Let the provider serialize its default value to discover the canonical keyword for an alias.
        // The probe is separate from the template and never receives a placeholder or a resolved value.
        try
        {
            if (builder.TryGetValue(keyword, out var defaultValue) && defaultValue != null)
            {
                builder[keyword] = defaultValue;
                var canonical = new DbConnectionStringBuilder { ConnectionString = builder.ConnectionString };
                return properties.FirstOrDefault(p => canonical.ContainsKey(p.DisplayName));
            }
        }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        finally
        {
            builder.Clear();
        }
        return null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Returns true only for a login error (SQL Server 18456, Postgres 28P01 or 28000, Oracle 1017) whose secret version
    /// changed on re-fetch. Any other error returns false without fetching.
    /// </remarks>
    public bool ShouldRetry(object? state, Exception openError, CancellationToken cancellationToken)
    {
        return state is State s && IsLoginFailure(openError) && s.Entry.Refresh(s.VersionId, ConnectionContext, cancellationToken);
    }

    /// <summary>Returns true when the exception (or an inner exception) is a database login failure.</summary>
    internal static bool IsLoginFailure(Exception exception)
    {
        for (var ex = exception; ex != null; ex = ex.InnerException)
        {
            switch (ex.GetType().Name)
            {
                case "SqlException": // SQL Server: login failed
                    if (ReadProperty(ex, "Number") is int sqlNumber && sqlNumber == 18456) return true;
                    break;
                case "PostgresException": // invalid_password, invalid_authorization_specification
                    var sqlState = ReadProperty(ex, "SqlState") as string;
                    if (sqlState == "28P01" || sqlState == "28000") return true;
                    break;
                case "OracleException": // ORA-01017: invalid username/password
                    if (ReadProperty(ex, "Number") is int oraNumber && oraNumber == 1017) return true;
                    break;
            }
        }
        return false;
    }

    // Reads a property by name, so that the provider's exception types need not be referenced here.
    private static object? ReadProperty(object target, string name)
    {
        try { return target.GetType().GetProperty(name)?.GetValue(target); }
        catch { return null; }
    }
}
