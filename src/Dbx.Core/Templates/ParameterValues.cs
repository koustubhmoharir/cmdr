namespace Dbx.Core.Templates;

/// <summary>
/// One SQL parameter's value, ready to bind.
/// </summary>
/// <param name="SqlName">The name the parameter has in the SQL text.</param>
/// <param name="Index">The zero-based position of the parameter, in the order of the values.</param>
/// <param name="Value">
/// The value: null is SQL NULL. For a LIKE slot, the pattern text with its <c>%</c> marks and escapes.
/// </param>
public sealed record BoundParameter(string SqlName, int Index, object? Value);

/// <summary>
/// The values of one execution of a query. Each template-level name is set once, and the set is
/// bound in the order of the SQL parameters.
/// </summary>
/// <remarks>
/// Setting a name assigns every slot that uses it. A plain slot takes the value as it is. A LIKE slot
/// takes the value as a pattern: its <c>%</c> marks and LIKE special characters are written by the
/// dialect. Single quotes are kept (the Go original drops them from bound values; dbx does not).
/// </remarks>
public sealed class ParameterValues
{
    private readonly TemplateParameters _parameters;
    private readonly object?[] _values;
    private readonly HashSet<string> _set = new(StringComparer.Ordinal);

    /// <summary>
    /// Creates an empty value set for the parameters.
    /// </summary>
    /// <param name="parameters">The parameters of the rendered query.</param>
    internal ParameterValues(TemplateParameters parameters)
    {
        _parameters = parameters;
        _values = new object?[parameters.Slots.Count];
    }

    /// <summary>
    /// Sets the value of a template-level parameter, on every slot that uses it. A null value is SQL
    /// NULL and counts as set. The whole assignment is checked first, so a rejected value leaves the
    /// previous state unchanged.
    /// </summary>
    /// <param name="name">The template-level name, as written after <c>@</c> in the template.</param>
    /// <param name="value">The value. For a LIKE parameter it must be a string.</param>
    /// <exception cref="DbxException">
    /// The template has no such parameter, or a LIKE parameter is given a value that is not text.
    /// </exception>
    public void Set(string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(name);
        int[]? indices = _parameters.SlotIndicesOf(name);
        if (indices is null)
        {
            throw new DbxException("the query has no parameter '" + name + "'");
        }

        var converted = new object?[indices.Length];
        for (int k = 0; k < indices.Length; k++)
        {
            ParameterSlot slot = _parameters.Slots[indices[k]];
            if (slot.LikePattern == LikePattern.None)
            {
                converted[k] = value;
                continue;
            }

            if (value is not string text)
            {
                throw new DbxException(
                    "the value of parameter '" + name + "' is used in a LIKE pattern and must be text");
            }

            converted[k] = _parameters.Dialect.MakeLikePattern(text, slot.LikePattern, quotesAndEscapeChar: false);
        }

        for (int k = 0; k < indices.Length; k++)
        {
            _values[indices[k]] = converted[k];
        }

        _set.Add(name);
    }

    /// <summary>
    /// Returns the values of all the SQL parameters, in index order, ready to bind.
    /// </summary>
    /// <returns>One bound parameter per slot.</returns>
    /// <exception cref="DbxException">Some template-level parameter has not been set. The message lists them, sorted.</exception>
    public IReadOnlyList<BoundParameter> Bind()
    {
        var unset = _parameters.Names.Where(name => !_set.Contains(name)).ToList();
        if (unset.Count > 0)
        {
            unset.Sort(StringComparer.Ordinal);
            throw new DbxException("parameters not set: " + string.Join(", ", unset));
        }

        var bound = new List<BoundParameter>(_parameters.Slots.Count);
        foreach (ParameterSlot slot in _parameters.Slots)
        {
            bound.Add(new BoundParameter(slot.SqlName, slot.Index, _values[slot.Index]));
        }

        return bound;
    }
}
