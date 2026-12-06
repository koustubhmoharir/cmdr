using System.Globalization;
using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Schema;

namespace Dbx.Tui;

/// <summary>
/// The schema of the connection tabs in the window: the names, loaded in the background when a connection tab opens; the columns that the
/// editors ask for, loaded one batch at a time per tab; the refresh (Alt+R); and the messages of the loads.
/// </summary>
/// <remarks>
/// Every load runs with the tab's token and its number. Its result is marshalled to the UI thread with <see cref="IApplication.Invoke(Action)"/>
/// and applied only while the tab still exists and the number is the current one (see <see cref="IsCurrent"/>); a cancelled load is silent. The
/// editors reach the window through the callbacks given to them (<see cref="SchemaInfoOf"/> and <see cref="RequestColumns"/>), and the window
/// tells them of each change with <see cref="NotifyEditors"/>.
/// </remarks>
internal sealed partial class MainWindow
{
    // The number format of the object cap in the message: digits in groups of three, separated by a space as in the design's wording.
    private static readonly NumberFormatInfo SpaceGrouping = new() { NumberGroupSeparator = " " };

    private readonly Dictionary<ConnectionTab, ConnectionSchema> _schemas = new();
    private ISchemaLoader _schemaLoader = null!;

    // The opener of the last configuration whose runners or loaders were made: the runners and the loader of one configuration share it, so that
    // its secrets are read once.
    private (DbxConfig Config, ConnectionOpener Opener)? _opener;

    /// <summary>
    /// The connection opener of a configuration: the same one for each call with the same configuration object. The window's default runners and
    /// loader of a configuration share it.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    private ConnectionOpener OpenerFor(DbxConfig configuration)
    {
        if (_opener is not { } cached || !ReferenceEquals(cached.Config, configuration))
        {
            _opener = (configuration, new ConnectionOpener(configuration));
        }

        return _opener.Value.Opener;
    }

    /// <summary>
    /// The schema of a connection tab: the names are loaded in the background, and the tab's editors are told when they arrive. Called when the
    /// tab opens.
    /// </summary>
    /// <param name="connection">The new connection tab.</param>
    private void OpenSchema(ConnectionTab connection)
    {
        var schema = new ConnectionSchema(_schemaLoader);
        _schemas[connection] = schema;
        StartNamesLoad(connection, schema, refresh: false);
    }

    /// <summary>The completion's view of a connection tab's schema: its names with the columns loaded, or null while the names are not loaded.</summary>
    /// <param name="connection">The connection tab.</param>
    internal ISchemaInfo? SchemaInfoOf(ConnectionTab connection) => _schemas.GetValueOrDefault(connection)?.Info;

    /// <summary>
    /// Asks for the columns of tables and views of a connection tab. The objects whose columns are not loaded, and not loading, join the queue; the
    /// queue is sent as one load when no column load runs. Objects that fail are not asked for again until a refresh.
    /// </summary>
    /// <param name="connection">The connection tab.</param>
    /// <param name="objects">The tables and views whose columns the completion wants.</param>
    internal void RequestColumns(ConnectionTab connection, IReadOnlyList<SchemaObject> objects)
    {
        if (!_schemas.TryGetValue(connection, out ConnectionSchema? schema) || schema.Names is null)
        {
            return;
        }

        schema.Queued.AddRange(schema.Columns.Request(objects));
        StartColumnLoad(connection, schema);
    }

    /// <summary>
    /// Starts the names load of a connection tab with its current number. Its result comes back to the UI thread tagged with the tab and the number.
    /// </summary>
    /// <param name="connection">The connection tab.</param>
    /// <param name="schema">Its schema state.</param>
    /// <param name="refresh">Whether the load is a refresh, which reports the counts when it is done.</param>
    private void StartNamesLoad(ConnectionTab connection, ConnectionSchema schema, bool refresh)
    {
        int load = schema.Load;
        Task<DbSchema> task = schema.Loader.LoadObjectsAsync(connection.Spec, schema.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => NamesLoaded(connection, schema, load, refresh, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // The names load's result, on the UI thread: the names are stored, the cap and the counts are reported, and the editors are told.
    private void NamesLoaded(ConnectionTab connection, ConnectionSchema schema, int load, bool refresh, Task<DbSchema> done)
    {
        if (!IsCurrent(connection, schema, load) || done.IsCanceled)
        {
            return;
        }

        if (done.IsFaulted)
        {
            ShowLoadFailure(connection, done.Exception!);
            return;
        }

        DbSchema names = done.Result;
        schema.SetNames(names);
        if (names.ObjectCapReached)
        {
            ShowMessage($"Schema of {connection.Title}: only the first {SchemaLoader.DefaultObjectCap.ToString("N0", SpaceGrouping)} objects were loaded.");
        }
        else if (refresh)
        {
            ShowMessage($"Schema of {connection.Title}: {Count(names, SchemaObjectKind.Table, "table", "tables")}, {Count(names, SchemaObjectKind.View, "view", "views")}");
        }

        NotifyEditors(connection);
    }

    // Sends the queued objects as one column load, when no column load of the tab runs and the queue is not empty.
    private void StartColumnLoad(ConnectionTab connection, ConnectionSchema schema)
    {
        if (schema.ColumnsRunning || schema.Queued.Count == 0)
        {
            return;
        }

        List<SchemaObject> batch = [.. schema.Queued];
        schema.Queued.Clear();
        schema.ColumnsRunning = true;
        int load = schema.Load;
        Task<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> task = schema.Loader.LoadColumnsAsync(connection.Spec, batch, schema.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => ColumnsLoaded(connection, schema, load, batch, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // A column load's result, on the UI thread: the batch is recorded as loaded or failed, the next queued batch starts, and the editors are told.
    private void ColumnsLoaded(
        ConnectionTab connection,
        ConnectionSchema schema,
        int load,
        List<SchemaObject> batch,
        Task<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> done)
    {
        if (!IsCurrent(connection, schema, load) || done.IsCanceled)
        {
            return;
        }

        schema.ColumnsRunning = false;
        if (done.IsFaulted)
        {
            schema.Columns.Failed(batch);
            ShowLoadFailure(connection, done.Exception!);
        }
        else
        {
            schema.Columns.Loaded(batch, done.Result);
        }

        StartColumnLoad(connection, schema);
        NotifyEditors(connection);
    }

    /// <summary>
    /// Refreshes the schema of the selected connection tab (Alt+R): its loads are cancelled, the names and the columns are cleared, the editors are
    /// told, and the names are loaded again. When they arrive the counts are shown.
    /// </summary>
    private void RefreshSchema()
    {
        if (Workspace.SelectedConnectionTab is not { } connection || !_schemas.TryGetValue(connection, out ConnectionSchema? schema))
        {
            return;
        }

        schema.Restart();
        NotifyEditors(connection);
        StartNamesLoad(connection, schema, refresh: true);
    }

    /// <summary>
    /// Drops the schema of each connection tab that is gone: its loads are cancelled and its state forgotten. Called when the window is drawn
    /// again after a change of the workspace.
    /// </summary>
    private void DropGoneSchemas()
    {
        foreach (ConnectionTab gone in _schemas.Keys.Where(connection => !Workspace.ConnectionTabs.Contains(connection)).ToList())
        {
            _schemas[gone].Cancel();
            _schemas.Remove(gone);
        }
    }

    /// <summary>The quit's cancellation: every connection tab's loads are cancelled. The quit does not wait for them.</summary>
    private void CancelSchemaLoads()
    {
        foreach (ConnectionSchema schema in _schemas.Values)
        {
            schema.Cancel();
        }
    }

    /// <summary>Tells every editor of a connection tab that its schema changed, so that each one re-filters or opens its completion.</summary>
    /// <param name="connection">The connection tab.</param>
    private void NotifyEditors(ConnectionTab connection)
    {
        foreach (QueryTab query in connection.QueryTabs)
        {
            if (_editors.TryGetValue(query, out QueryEditor? editor))
            {
                editor.SchemaChanged();
            }
        }
    }

    // Whether a load's result still applies: its tab exists, with the same schema state, and the load is the current one.
    private bool IsCurrent(ConnectionTab connection, ConnectionSchema schema, int load) =>
        _schemas.TryGetValue(connection, out ConnectionSchema? current) && ReferenceEquals(current, schema) && schema.Load == load;

    // A failed load is the tab's message: a DbxException's message, or, for any other exception, its type only (as the connecting dialog says it),
    // because completion is a help that must never bring the window down.
    private void ShowLoadFailure(ConnectionTab connection, AggregateException exception)
    {
        Exception error = exception.InnerException ?? exception;
        string detail = error is DbxException failure ? failure.Message : $"unexpected error: {error.GetType().Name}";
        ShowMessage($"Schema of {connection.Title}: {detail}");
    }

    // The count of one kind of object, in words: "1 table", "3 tables".
    private static string Count(DbSchema names, SchemaObjectKind kind, string one, string many)
    {
        int count = names.Objects.Count(obj => obj.Kind == kind);
        return count == 1 ? $"1 {one}" : $"{count} {many}";
    }
}
