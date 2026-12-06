using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Schema;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// One names load of the fake loader: the spec and token it was given, and a gate that the test completes with <see cref="Complete"/> or
/// <see cref="Fail"/>. The gate is a plain task completion, so its continuations run where the test completes it (the UI thread in a step).
/// The gate does not follow the token: a load that the window cancelled still completes when the test says so, as a real load may, and the
/// window must drop that late result.
/// </summary>
internal sealed class FakeNamesLoad
{
    /// <summary>Creates the record of a load.</summary>
    /// <param name="spec">The connection asked for.</param>
    /// <param name="token">The token of the load.</param>
    public FakeNamesLoad(ConnectionSpec spec, CancellationToken token)
    {
        Spec = spec;
        Token = token;
        Gate = new TaskCompletionSource<DbSchema>();
    }

    /// <summary>The connection the load was asked for.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The token the window cancelled or did not cancel.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the load's task.</summary>
    public TaskCompletionSource<DbSchema> Gate { get; }

    /// <summary>Completes the load with names.</summary>
    /// <param name="names">The names.</param>
    public void Complete(DbSchema names) => Gate.TrySetResult(names);

    /// <summary>Fails the load with a <see cref="DbxException"/> of the message.</summary>
    /// <param name="message">The message.</param>
    public void Fail(string message) => Gate.TrySetException(new DbxException(message));
}

/// <summary>
/// One column load of the fake loader: the spec, the objects and the token it was given, and a gate that the test completes with
/// <see cref="Complete"/> or <see cref="Fail"/>.
/// </summary>
internal sealed class FakeColumnsLoad
{
    /// <summary>Creates the record of a load.</summary>
    /// <param name="spec">The connection asked for.</param>
    /// <param name="objects">The objects asked for, in the order given.</param>
    /// <param name="token">The token of the load.</param>
    public FakeColumnsLoad(ConnectionSpec spec, IReadOnlyList<SchemaObject> objects, CancellationToken token)
    {
        Spec = spec;
        Objects = objects;
        Token = token;
        Gate = new TaskCompletionSource<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>>();
    }

    /// <summary>The connection the load was asked for.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The objects the load was asked for.</summary>
    public IReadOnlyList<SchemaObject> Objects { get; }

    /// <summary>The token the window cancelled or did not cancel.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the load's task.</summary>
    public TaskCompletionSource<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> Gate { get; }

    /// <summary>Completes the load with the columns of the objects.</summary>
    /// <param name="columns">The columns by object.</param>
    public void Complete(IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>> columns) => Gate.TrySetResult(columns);

    /// <summary>Fails the load with a <see cref="DbxException"/> of the message.</summary>
    /// <param name="message">The message.</param>
    public void Fail(string message) => Gate.TrySetException(new DbxException(message));
}

/// <summary>
/// A schema loader whose loads end when the test says so. Each load is recorded, in order, with its spec, its objects and its token. A load
/// that the test does not complete stays pending, so a test that loads no schema is not affected by it.
/// </summary>
internal sealed class FakeSchemaLoader : ISchemaLoader
{
    /// <summary>The names loads asked of this loader, in order.</summary>
    public List<FakeNamesLoad> NamesLoads { get; } = [];

    /// <summary>The column loads asked of this loader, in order.</summary>
    public List<FakeColumnsLoad> ColumnLoads { get; } = [];

    /// <inheritdoc/>
    public Task<DbSchema> LoadObjectsAsync(ConnectionSpec spec, CancellationToken token)
    {
        var load = new FakeNamesLoad(spec, token);
        NamesLoads.Add(load);
        return load.Gate.Task;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> LoadColumnsAsync(
        ConnectionSpec spec,
        IReadOnlyList<SchemaObject> objects,
        CancellationToken token)
    {
        var load = new FakeColumnsLoad(spec, objects, token);
        ColumnLoads.Add(load);
        return load.Gate.Task;
    }
}
