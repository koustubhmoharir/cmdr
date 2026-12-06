namespace Dbx.Core.Schema;

/// <summary>
/// The read-only view of a connection's schema that completion uses: the names of <see cref="DbSchema"/> and the columns the cache
/// holds. Lookups follow the rules of <see cref="DbSchema"/>.
/// </summary>
public interface ISchemaInfo
{
    /// <summary>The schemas of the database, excluding the system schemas.</summary>
    IReadOnlyList<string> Schemas { get; }

    /// <summary>The schemas of the search path, in search order.</summary>
    IReadOnlyList<string> SearchPath { get; }

    /// <summary>True when the object listing stopped at the object cap.</summary>
    bool ObjectCapReached { get; }

    /// <summary>The tables and views, in the order listed.</summary>
    IReadOnlyList<SchemaObject> Objects { get; }

    /// <summary>The routines, in the order listed.</summary>
    IReadOnlyList<SchemaRoutine> Routines { get; }

    /// <summary>The schema's name as the database spells it, or null when there is none or the match is ambiguous.</summary>
    /// <param name="name">The schema's name.</param>
    string? SchemaNamed(string name);

    /// <summary>The tables and views of a schema; empty when the schema is not found.</summary>
    /// <param name="schema">The schema's name.</param>
    IReadOnlyList<SchemaObject> ObjectsIn(string schema);

    /// <summary>The table or view with the given schema and name, or null.</summary>
    /// <param name="schema">The schema's name.</param>
    /// <param name="name">The object's name.</param>
    SchemaObject? FindObject(string schema, string name);

    /// <summary>The table or view for an unqualified name, resolved through the search path, then by uniqueness; or null.</summary>
    /// <param name="name">The object's name.</param>
    SchemaObject? ResolveObject(string name);

    /// <summary>The routines of a schema; empty when the schema is not found.</summary>
    /// <param name="schema">The schema's name.</param>
    IReadOnlyList<SchemaRoutine> RoutinesIn(string schema);

    /// <summary>The routine with the given schema and name, or null.</summary>
    /// <param name="schema">The schema's name.</param>
    /// <param name="name">The routine's name.</param>
    SchemaRoutine? FindRoutine(string schema, string name);

    /// <summary>The routine for an unqualified name, resolved as <see cref="ResolveObject"/> resolves objects; or null.</summary>
    /// <param name="name">The routine's name.</param>
    SchemaRoutine? ResolveRoutine(string name);

    /// <summary>The columns of an object in ordinal order when they are loaded; null when they are not.</summary>
    /// <param name="obj">The object.</param>
    IReadOnlyList<SchemaColumn>? ColumnsOf(SchemaObject obj);
}
