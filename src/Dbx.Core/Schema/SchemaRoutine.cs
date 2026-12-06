namespace Dbx.Core.Schema;

/// <summary>Whether a routine is called as a function or run as a procedure.</summary>
public enum SchemaRoutineKind
{
    /// <summary>A function, including an aggregate, a window function or a table-valued function.</summary>
    Function,

    /// <summary>A stored procedure.</summary>
    Procedure,
}

/// <summary>
/// A routine of a database. On PostgreSQL overloads share a name, so the listing holds one routine per schema and name; its kind is
/// the kind of the first overload listed.
/// </summary>
/// <param name="Schema">The schema's name.</param>
/// <param name="Name">The routine's name.</param>
/// <param name="Kind">Whether the routine is a function or a procedure.</param>
public sealed record SchemaRoutine(string Schema, string Name, SchemaRoutineKind Kind);
