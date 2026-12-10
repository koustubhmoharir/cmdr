using System.Data.Common;
using System.Globalization;
using Dbx.Core.Config;
using Dbx.Core.Providers;

namespace Dbx.Core.Activity;

/// <summary>
/// Tells whether two connections are to the same database server, for the activity view: a session of one server is not a session of
/// another, even when the two have the same session id. Pure: no connection is opened and no secret is resolved.
/// </summary>
public static class ActivityServers
{
    // The default port of PostgreSQL, used when the connection string names no port.
    private const int PostgreSqlDefaultPort = 5432;

    // The keywords that name the host, in the order they are read: the PostgreSQL keywords, then the SQL Server ones.
    private static readonly string[] HostKeywords = ["Host", "Server", "Data Source", "Address", "Addr", "Network Address"];

    /// <summary>
    /// True when both connections are to the same server: the same provider, and the same server key (see <see cref="ServerKey"/>), compared
    /// ignoring case. When either key cannot be read, the connections are the same server only when they have the same name.
    /// </summary>
    /// <param name="a">The first connection.</param>
    /// <param name="b">The second connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is <c>null</c>.</exception>
    public static bool SameServer(ConnectionSpec a, ConnectionSpec b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (!string.Equals(a.ProviderInfo.InvariantName, b.ProviderInfo.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? left = ServerKey(a);
        string? right = ServerKey(b);
        if (left is null || right is null)
        {
            return string.Equals(a.Name, b.Name, StringComparison.Ordinal);
        }

        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The server a connection is to, as the text of its host and port: the host from the first of the host keywords the string names
    /// (<c>Host</c>, <c>Server</c>, <c>Data Source</c>, <c>Address</c>, <c>Addr</c> or <c>Network Address</c>), with the port (<c>Port</c>; 5432
    /// for PostgreSQL when none is named). Null when the string does not parse or names no host. A secret placeholder is read as the text it is.
    /// </summary>
    /// <param name="spec">The connection.</param>
    internal static string? ServerKey(ConnectionSpec spec)
    {
        DbConnectionStringBuilder builder;
        try
        {
            builder = new DbConnectionStringBuilder { ConnectionString = spec.ConnectionString };
        }
        catch (ArgumentException)
        {
            return null;
        }

        string? host = null;
        foreach (string keyword in HostKeywords)
        {
            if (builder.TryGetValue(keyword, out object? value) && Text(value) is { Length: > 0 } text)
            {
                host = text;
                break;
            }
        }

        if (host is null)
        {
            return null;
        }

        string port = builder.TryGetValue("Port", out object? named) && Text(named) is { Length: > 0 } namedPort
            ? namedPort
            : IsPostgreSql(spec) ? PostgreSqlDefaultPort.ToString(CultureInfo.InvariantCulture) : string.Empty;
        return port.Length == 0 ? host : host + ":" + port;
    }

    private static bool IsPostgreSql(ConnectionSpec spec) =>
        string.Equals(spec.ProviderInfo.InvariantName, KnownProviders.PostgreSql.InvariantName, StringComparison.OrdinalIgnoreCase);

    private static string? Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();
}
