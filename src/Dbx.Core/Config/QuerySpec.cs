namespace Dbx.Core.Config;

/// <summary>
/// A saved query of a connection: its name, its SQL template text exactly as the file holds it, and the parameters it declares.
/// The query belongs to one connection, whose variables its template may use.
/// </summary>
/// <param name="Name">The query's name, unique within its connection.</param>
/// <param name="Sql">The SQL template, unchanged.</param>
/// <param name="Parameters">The declared parameters, in file order. Empty when none are declared.</param>
public sealed record QuerySpec(string Name, string Sql, IReadOnlyList<ParameterSpec> Parameters);
