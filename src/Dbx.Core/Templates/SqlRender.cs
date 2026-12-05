namespace Dbx.Core.Templates;

/// <summary>
/// The result of rendering a template for one dialect. Rendering never fails: a variable that is
/// missing, or not used, is reported here and the caller decides whether that is an error.
/// </summary>
public sealed class SqlRender
{
    /// <summary>
    /// Creates the result.
    /// </summary>
    /// <param name="sql">The SQL text, with the missing placeholders kept as <c>{{…}}</c>.</param>
    /// <param name="missingVariables">The variables the template uses but the caller did not supply.</param>
    /// <param name="unusedVariables">The variables the caller supplied but the template did not use.</param>
    /// <param name="parameters">The SQL parameters the text uses.</param>
    internal SqlRender(
        string sql,
        IReadOnlyList<string> missingVariables,
        IReadOnlyList<string> unusedVariables,
        TemplateParameters parameters)
    {
        Sql = sql;
        MissingVariables = missingVariables;
        UnusedVariables = unusedVariables;
        Parameters = parameters;
    }

    /// <summary>
    /// The SQL text. A placeholder whose variable is missing stays as <c>{{…}}</c> (with any
    /// <c>%</c> it absorbed), so the caller can see what was not filled in.
    /// </summary>
    public string Sql { get; }

    /// <summary>
    /// The distinct variable names the template uses that the caller did not supply, in the order they
    /// first appear in the template.
    /// </summary>
    public IReadOnlyList<string> MissingVariables { get; }

    /// <summary>
    /// The variable names the caller supplied that the template did not use, sorted in ordinal order.
    /// </summary>
    public IReadOnlyList<string> UnusedVariables { get; }

    /// <summary>
    /// The SQL parameters the text uses. Create the values for an execution with
    /// <see cref="TemplateParameters.New"/>.
    /// </summary>
    public TemplateParameters Parameters { get; }
}
