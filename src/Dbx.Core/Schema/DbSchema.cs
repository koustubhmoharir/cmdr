namespace Dbx.Core.Schema;

/// <summary>
/// The names of a database as dbx loads them: its schemas, its tables and views, its routines and the search path. It is immutable,
/// and every lookup is a dictionary lookup, because completion asks on every keystroke.
/// </summary>
/// <remarks>
/// Names match ignoring case. When several names match ignoring case (PostgreSQL allows <c>Users</c> and <c>users</c> in one schema),
/// the exact spelling wins; when none is exact and more than one matches, the lookup finds nothing. A bare name is resolved first
/// through the search path, schema by schema in path order, and then in any schema where the name is unique.
/// <see cref="ObjectCapReached"/> says the listing stopped at the object cap; the objects listed are the first in order.
/// The columns of the objects are not here; see <see cref="SchemaColumns"/>.
/// </remarks>
public sealed class DbSchema
{
    private readonly IReadOnlyList<string> schemas;
    private readonly IReadOnlyList<SchemaObject> objects;
    private readonly IReadOnlyList<SchemaRoutine> routines;
    private readonly IReadOnlyList<string> searchPath;
    private readonly NameIndex<SchemaObject> objectIndex;
    private readonly NameIndex<SchemaRoutine> routineIndex;
    private readonly Dictionary<string, List<string>> schemaNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates the names of a database. The lists are copied; duplicates are dropped.</summary>
    /// <param name="schemas">The schemas, in the order to list them.</param>
    /// <param name="objects">The tables and views.</param>
    /// <param name="routines">The routines, one per schema and name.</param>
    /// <param name="searchPath">The schemas of the search path, in search order.</param>
    /// <param name="objectCapReached">True when the listing stopped at the object cap.</param>
    /// <exception cref="ArgumentNullException">A list is null.</exception>
    public DbSchema(
        IEnumerable<string> schemas,
        IEnumerable<SchemaObject> objects,
        IEnumerable<SchemaRoutine> routines,
        IEnumerable<string> searchPath,
        bool objectCapReached)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(routines);
        ArgumentNullException.ThrowIfNull(searchPath);
        this.schemas = schemas.Distinct(StringComparer.Ordinal).ToList().AsReadOnly();
        this.objects = objects.Distinct().ToList().AsReadOnly();
        this.routines = routines.Distinct().ToList().AsReadOnly();
        this.searchPath = searchPath.Distinct(StringComparer.Ordinal).ToList().AsReadOnly();
        ObjectCapReached = objectCapReached;
        objectIndex = new NameIndex<SchemaObject>(this.objects, o => o.Schema, o => o.Name);
        routineIndex = new NameIndex<SchemaRoutine>(this.routines, r => r.Schema, r => r.Name);
        foreach (string schema in this.schemas)
        {
            if (!schemaNames.TryGetValue(schema, out List<string>? names))
            {
                names = [];
                schemaNames[schema] = names;
            }

            names.Add(schema);
        }
    }

    /// <summary>A schema listing with nothing in it: no schemas, objects, routines or search path.</summary>
    public static DbSchema Empty { get; } = new([], [], [], [], false);

    /// <summary>The schemas of the database, excluding the system schemas, in the order listed.</summary>
    public IReadOnlyList<string> Schemas => schemas;

    /// <summary>The schemas of the search path, in search order. Empty for <see cref="Empty"/>.</summary>
    public IReadOnlyList<string> SearchPath => searchPath;

    /// <summary>True when the listing stopped at the object cap, so some objects are not listed.</summary>
    public bool ObjectCapReached { get; }

    /// <summary>The tables and views, in the order listed.</summary>
    public IReadOnlyList<SchemaObject> Objects => objects;

    /// <summary>The routines, in the order listed, one per schema and name.</summary>
    public IReadOnlyList<SchemaRoutine> Routines => routines;

    /// <summary>
    /// The schema with the given name. The exact spelling wins; otherwise the only schema that matches ignoring case.
    /// </summary>
    /// <param name="name">The schema's name.</param>
    /// <returns>The schema's name as the database spells it, or null when there is none or the match is ambiguous.</returns>
    public string? SchemaNamed(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!schemaNames.TryGetValue(name, out List<string>? candidates))
        {
            return null;
        }

        foreach (string candidate in candidates)
        {
            if (string.Equals(candidate, name, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>The tables and views of a schema, in the order listed. Empty when the schema is not found.</summary>
    /// <param name="schema">The schema's name, matched as <see cref="SchemaNamed"/> matches it.</param>
    public IReadOnlyList<SchemaObject> ObjectsIn(string schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        string? exact = SchemaNamed(schema);
        return exact is null ? [] : objectIndex.InSchema(exact);
    }

    /// <summary>The table or view with the given schema and name.</summary>
    /// <param name="schema">The schema's name.</param>
    /// <param name="name">The object's name.</param>
    /// <returns>The object, or null when there is none or the match is ambiguous.</returns>
    public SchemaObject? FindObject(string schema, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);
        return objectIndex.Find(schema, name);
    }

    /// <summary>
    /// The table or view for a name that is not qualified: first in each schema of the search path, in order, then in any schema
    /// where the name is unique.
    /// </summary>
    /// <param name="name">The object's name.</param>
    /// <returns>The object, or null when none matches or the fallback is ambiguous.</returns>
    public SchemaObject? ResolveObject(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return objectIndex.Resolve(searchPath, name);
    }

    /// <summary>The routines of a schema, in the order listed. Empty when the schema is not found.</summary>
    /// <param name="schema">The schema's name, matched as <see cref="SchemaNamed"/> matches it.</param>
    public IReadOnlyList<SchemaRoutine> RoutinesIn(string schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        string? exact = SchemaNamed(schema);
        return exact is null ? [] : routineIndex.InSchema(exact);
    }

    /// <summary>The routine with the given schema and name.</summary>
    /// <param name="schema">The schema's name.</param>
    /// <param name="name">The routine's name.</param>
    /// <returns>The routine, or null when there is none or the match is ambiguous.</returns>
    public SchemaRoutine? FindRoutine(string schema, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);
        return routineIndex.Find(schema, name);
    }

    /// <summary>The routine for a name that is not qualified; the rule is that of <see cref="ResolveObject"/>.</summary>
    /// <param name="name">The routine's name.</param>
    /// <returns>The routine, or null when none matches or the fallback is ambiguous.</returns>
    public SchemaRoutine? ResolveRoutine(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return routineIndex.Resolve(searchPath, name);
    }
}
