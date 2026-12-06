using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Schema;

namespace Dbx.Tui;

/// <summary>
/// Loads the names and the columns of a connection's database for the window's connection tabs. The window holds one per configuration, made
/// with the configuration's query runners so that both share one <see cref="ConnectionOpener"/>. Tests substitute fakes, driven by gates.
/// </summary>
internal interface ISchemaLoader
{
    /// <summary>Lists the schemas, the search path, the tables and views and the routines of the connection's database.</summary>
    /// <param name="spec">The connection to list.</param>
    /// <param name="token">Cancels the load.</param>
    /// <returns>The names. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<DbSchema> LoadObjectsAsync(ConnectionSpec spec, CancellationToken token);

    /// <summary>Loads the columns of the given tables and views.</summary>
    /// <param name="spec">The connection the objects belong to.</param>
    /// <param name="objects">The tables and views whose columns are wanted.</param>
    /// <param name="token">Cancels the load.</param>
    /// <returns>The columns by object, as <see cref="SchemaLoader.LoadColumnsAsync"/> returns them.</returns>
    Task<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> LoadColumnsAsync(
        ConnectionSpec spec,
        IReadOnlyList<SchemaObject> objects,
        CancellationToken token);
}

/// <summary>The loader of the application: a <see cref="SchemaLoader"/> of the configuration, which opens its connections through the shared opener.</summary>
internal sealed class CoreSchemaLoader : ISchemaLoader
{
    private readonly SchemaLoader _loader;

    /// <summary>Wraps a loader.</summary>
    /// <param name="loader">The core loader of the configuration.</param>
    public CoreSchemaLoader(SchemaLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    /// <inheritdoc/>
    public Task<DbSchema> LoadObjectsAsync(ConnectionSpec spec, CancellationToken token) => _loader.LoadObjectsAsync(spec, token);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> LoadColumnsAsync(
        ConnectionSpec spec,
        IReadOnlyList<SchemaObject> objects,
        CancellationToken token) => _loader.LoadColumnsAsync(spec, objects, token);
}
