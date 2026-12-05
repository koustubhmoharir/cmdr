using Dbx.Core.Config;

namespace Dbx.Core.Queries;

/// <summary>
/// A query that dbx ships for a provider: its name in the query menu, its SQL template, and the parameters the template uses,
/// declared like a saved query's parameters.
/// </summary>
/// <param name="Name">The name the query is listed under; unique within its provider.</param>
/// <param name="Sql">The SQL template, written with <c>{{@name}}</c> for values and no hand-written quotes around them.</param>
/// <param name="Parameters">The declared parameters: exactly the parameters of the template, in the order they are asked for.</param>
public sealed record BuiltInQuery(string Name, string Sql, IReadOnlyList<ParameterSpec> Parameters);
