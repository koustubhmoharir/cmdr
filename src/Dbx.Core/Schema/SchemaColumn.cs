namespace Dbx.Core.Schema;

/// <summary>
/// A column of a table or view.
/// </summary>
/// <param name="Name">The column's name, as the database spells it.</param>
/// <param name="DataType">The data type as text, formatted as dbx's built-in "Columns of a table" query formats it, such as <c>integer</c>, <c>varchar(50)</c>.</param>
/// <param name="Ordinal">The column's position in the object, from 1.</param>
public sealed record SchemaColumn(string Name, string DataType, int Ordinal);
