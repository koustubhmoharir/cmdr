using Dbx.Core.Schema;

namespace Dbx.Tui;

/// <summary>
/// The schema of one connection tab, as the window keeps it: the names (null until they are loaded), the column cache, the number of the
/// current load, the cancellation of the tab's loads, the objects waiting for a column load and whether a column load runs. The loader is the
/// one the tab was opened with. UI thread only.
/// </summary>
/// <remarks>
/// A load's result is applied only while its number is the current one (see <see cref="Restart"/>). <see cref="Info"/> is the completion's view
/// of the schema: the names and the columns loaded so far, or null while the names are not loaded.
/// </remarks>
internal sealed class ConnectionSchema
{
    private CancellationTokenSource _cancellation = new();

    /// <summary>Creates the schema state of a connection tab, whose names are not loaded yet.</summary>
    /// <param name="loader">The loader the tab's loads are made with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="loader"/> is <c>null</c>.</exception>
    public ConnectionSchema(ISchemaLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        Loader = loader;
    }

    /// <summary>The loader the tab's loads are made with.</summary>
    public ISchemaLoader Loader { get; }

    /// <summary>The names of the database, or null until they are loaded (and while a refresh reloads them).</summary>
    public DbSchema? Names { get; private set; }

    /// <summary>The completion's view of the schema: the names with the columns loaded so far; null while <see cref="Names"/> is null.</summary>
    public ISchemaInfo? Info { get; private set; }

    /// <summary>The column cache: the state of each table's and view's columns.</summary>
    public SchemaColumns Columns { get; } = new();

    /// <summary>The number of the current load. Each refresh makes a new one, and a result of an older number is dropped.</summary>
    public int Load { get; private set; }

    /// <summary>The token of the tab's loads. It is cancelled when the tab closes or the schema is refreshed.</summary>
    public CancellationToken Token => _cancellation.Token;

    /// <summary>The objects whose columns wait for the next column load, in request order.</summary>
    public List<SchemaObject> Queued { get; } = [];

    /// <summary>Whether a column load runs. Only one runs at a time per tab.</summary>
    public bool ColumnsRunning { get; set; }

    /// <summary>Stores the names that were loaded, with the column cache as it is.</summary>
    /// <param name="names">The names.</param>
    public void SetNames(DbSchema names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Names = names;
        Info = new SchemaInfo(names, Columns);
    }

    /// <summary>
    /// Starts over for a refresh: the loads so far are cancelled and their results dropped, the names and the columns are cleared, and the
    /// queue is emptied. The caller starts the names load with the new number.
    /// </summary>
    public void Restart()
    {
        CancellationTokenSource previous = _cancellation;
        _cancellation = new CancellationTokenSource();
        Load++;
        Names = null;
        Info = null;
        Columns.Clear();
        Queued.Clear();
        ColumnsRunning = false;
        previous.Cancel();
    }

    /// <summary>Cancels the tab's loads, when the tab closes or the quit ends them. Their results are then dropped.</summary>
    public void Cancel() => _cancellation.Cancel();
}
