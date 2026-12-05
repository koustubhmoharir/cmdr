namespace Dbx.Core.Templates;

/// <summary>
/// How a dialect marks a query parameter in the SQL text, so the caller knows how to bind it.
/// </summary>
public enum ParameterStyle
{
    /// <summary>Parameters are named (<c>@name</c>, <c>:name</c>); the value is bound by name.</summary>
    Named,

    /// <summary>Parameters are numbered (<c>$1</c>, <c>$2</c>); the value is bound by position.</summary>
    Positional,
}
