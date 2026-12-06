namespace Dbx.Core.Schema;

/// <summary>
/// A table or view of a database. Names are exactly as the database spells them; equality is ordinal, so two objects whose names
/// differ only in case are different objects (PostgreSQL allows both <c>Users</c> and <c>users</c>).
/// </summary>
/// <param name="Schema">The schema's name.</param>
/// <param name="Name">The object's name.</param>
/// <param name="Kind">Whether the object is a table or a view.</param>
public sealed record SchemaObject(string Schema, string Name, SchemaObjectKind Kind);
