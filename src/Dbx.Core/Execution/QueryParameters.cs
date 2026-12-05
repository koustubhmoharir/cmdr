using Dbx.Core.Config;
using Dbx.Core.Templates;

namespace Dbx.Core.Execution;

/// <summary>One parameter a query asks for: its template-level name and the spec the field is made from.</summary>
/// <param name="Name">The name as written after <c>@</c> in the template.</param>
/// <param name="Spec">The declared spec of the parameter, or a text spec with no default and not nullable when none is declared.</param>
public sealed record ParameterField(string Name, ParameterSpec Spec);

/// <summary>
/// The parameters of a query text: the fields the parameters dialog shows before a run, and the values that a run binds.
/// </summary>
public static class QueryParameters
{
    /// <summary>
    /// The fields of a query text: one per distinct template parameter, in the order each first appears in the text. A parameter
    /// with a declared spec (matched by name, ordinal) takes that spec; an undeclared one is text, with no default, not nullable.
    /// </summary>
    /// <param name="text">The query text, a template.</param>
    /// <param name="spec">The connection the query runs on; its dialect and variables are used to render the text.</param>
    /// <param name="declared">The parameters the saved query declares; empty for built-in or unsaved text.</param>
    /// <returns>The fields. Empty when the provider has no dialect, when the text does not parse, or when a variable is missing: the
    /// run reports those errors.</returns>
    public static IReadOnlyList<ParameterField> Fields(string text, ConnectionSpec spec, IReadOnlyList<ParameterSpec> declared)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(declared);

        ISqlDialect? dialect = spec.ProviderInfo.Dialect;
        if (dialect is null)
        {
            return [];
        }

        SqlRender render;
        try
        {
            render = SqlTemplate.Parse(text).Render(dialect, spec.VariableMap);
        }
        catch (SqlTemplateException)
        {
            return [];
        }

        if (render.MissingVariables.Count > 0)
        {
            return [];
        }

        var fields = new List<ParameterField>(render.Parameters.Names.Count);
        foreach (string name in render.Parameters.Names)
        {
            ParameterSpec? found = declared.FirstOrDefault(parameter => string.Equals(parameter.Name, name, StringComparison.Ordinal));
            ParameterSpec field = found ?? new ParameterSpec(name, ParameterType.Text, false, null, false);
            fields.Add(new ParameterField(name, field));
        }

        return fields.AsReadOnly();
    }

    /// <summary>
    /// The values of a query text, made from the given name and value pairs, ready for <see cref="QuerySession"/>'s run with values.
    /// </summary>
    /// <param name="text">The query text, a template, as the run will receive it.</param>
    /// <param name="spec">The connection the query runs on.</param>
    /// <param name="values">One pair per parameter: the template-level name and the value (as <see cref="ParameterInput.Parse"/> gives it).</param>
    /// <returns>The values, set for every parameter of the text.</returns>
    /// <exception cref="DbxException">
    /// The provider has no dialect; the text does not parse or a variable is missing; a name is not a parameter of the text; a name is
    /// given twice; a parameter has no value; or a value does not fit its parameter (a LIKE parameter needs text).
    /// </exception>
    public static ParameterValues Values(string text, ConnectionSpec spec, IReadOnlyList<(string Name, object? Value)> values)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(values);

        ISqlDialect? dialect = spec.ProviderInfo.Dialect;
        if (dialect is null)
        {
            throw new DbxException("provider " + spec.ProviderInfo.DisplayName + " has no SQL dialect, so its queries take no parameters");
        }

        SqlRender render = SqlTemplate.Parse(text).Render(dialect, spec.VariableMap);
        if (render.MissingVariables.Count > 0)
        {
            throw new DbxException(
                "the query uses variable '" + render.MissingVariables[0] + "', which connection '" + spec.Name + "' does not define in variables");
        }

        ParameterValues bound = render.Parameters.New();
        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string name, object? value) in values)
        {
            ArgumentNullException.ThrowIfNull(name);
            if (!given.Add(name))
            {
                throw new DbxException("the parameter '" + name + "' is given more than once");
            }

            bound.Set(name, value);
        }

        var missing = render.Parameters.Names.Where(name => !given.Contains(name)).ToList();
        if (missing.Count > 0)
        {
            missing.Sort(StringComparer.Ordinal);
            throw new DbxException("parameters not set: " + string.Join(", ", missing));
        }

        return bound;
    }
}
