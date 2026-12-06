namespace Dbx.Core.Schema;

/// <summary>
/// The <see cref="ISchemaInfo"/> of a connection: a <see cref="DbSchema"/> for the names and a <see cref="SchemaColumns"/> for the
/// columns. It only forwards; the two stay owned by the caller.
/// </summary>
public sealed class SchemaInfo : ISchemaInfo
{
    private readonly DbSchema schema;
    private readonly SchemaColumns columns;

    /// <summary>Combines a schema listing and a column cache.</summary>
    /// <param name="schema">The names of the database.</param>
    /// <param name="columns">The columns loaded so far.</param>
    public SchemaInfo(DbSchema schema, SchemaColumns columns)
    {
        this.schema = schema ?? throw new ArgumentNullException(nameof(schema));
        this.columns = columns ?? throw new ArgumentNullException(nameof(columns));
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Schemas => schema.Schemas;

    /// <inheritdoc />
    public IReadOnlyList<string> SearchPath => schema.SearchPath;

    /// <inheritdoc />
    public bool ObjectCapReached => schema.ObjectCapReached;

    /// <inheritdoc />
    public IReadOnlyList<SchemaObject> Objects => schema.Objects;

    /// <inheritdoc />
    public IReadOnlyList<SchemaRoutine> Routines => schema.Routines;

    /// <inheritdoc />
    public string? SchemaNamed(string name) => schema.SchemaNamed(name);

    /// <inheritdoc />
    public IReadOnlyList<SchemaObject> ObjectsIn(string schemaName) => schema.ObjectsIn(schemaName);

    /// <inheritdoc />
    public SchemaObject? FindObject(string schemaName, string name) => schema.FindObject(schemaName, name);

    /// <inheritdoc />
    public SchemaObject? ResolveObject(string name) => schema.ResolveObject(name);

    /// <inheritdoc />
    public IReadOnlyList<SchemaRoutine> RoutinesIn(string schemaName) => schema.RoutinesIn(schemaName);

    /// <inheritdoc />
    public SchemaRoutine? FindRoutine(string schemaName, string name) => schema.FindRoutine(schemaName, name);

    /// <inheritdoc />
    public SchemaRoutine? ResolveRoutine(string name) => schema.ResolveRoutine(name);

    /// <inheritdoc />
    public IReadOnlyList<SchemaColumn>? ColumnsOf(SchemaObject obj) => columns.ColumnsOf(obj);
}
