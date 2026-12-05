namespace Dbx.Core.Execution;

/// <summary>A column of a result set.</summary>
/// <param name="Name">The column name as the query names it.</param>
/// <param name="DataTypeName">The database's name for the column's type, as the provider reports it.</param>
/// <param name="FieldType">The .NET type the provider returns for the column.</param>
public sealed record ResultColumn(string Name, string DataTypeName, Type FieldType);
