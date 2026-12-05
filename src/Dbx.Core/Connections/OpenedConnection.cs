using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Templates;

namespace Dbx.Core.Connections;

/// <summary>
/// An open database connection with the connection it was opened for. Disposing it closes the connection. Only
/// <see cref="ConnectionOpener"/> creates one.
/// </summary>
public sealed class OpenedConnection : IAsyncDisposable, IDisposable
{
    internal OpenedConnection(ConnectionSpec spec, DbConnection connection, ISqlDialect? dialect)
    {
        Spec = spec;
        Connection = connection;
        Dialect = dialect;
    }

    /// <summary>The connection of the configuration file that was opened.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The open connection. Its connection string holds the resolved secrets; do not show it.</summary>
    public DbConnection Connection { get; }

    /// <summary>The SQL dialect of the connection's provider, or null when templates are not supported for it.</summary>
    public ISqlDialect? Dialect { get; }

    /// <summary>Closes and disposes the connection.</summary>
    public void Dispose() => Connection.Dispose();

    /// <summary>Closes and disposes the connection.</summary>
    public ValueTask DisposeAsync() => Connection.DisposeAsync();
}
