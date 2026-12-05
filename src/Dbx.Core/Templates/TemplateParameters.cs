namespace Dbx.Core.Templates;

/// <summary>
/// One SQL parameter of a rendered query. A template parameter that is used in several forms (plain,
/// or with a <c>%</c> on one or both sides) has one slot for each form.
/// </summary>
/// <param name="Name">The template-level name, as written after <c>@</c>.</param>
/// <param name="SqlName">The name the parameter has in the SQL text.</param>
/// <param name="Index">The zero-based position of the slot; the order of the bound values.</param>
/// <param name="LikePattern">Which <c>%</c> sides the value gets.</param>
public sealed record ParameterSlot(string Name, string SqlName, int Index, LikePattern LikePattern);

/// <summary>
/// The parameters a rendered query expects, as the template declares them. Create a
/// <see cref="ParameterValues"/> for each execution with <see cref="New"/>.
/// </summary>
public sealed class TemplateParameters
{
    private readonly Dictionary<string, int[]> _indicesByName;

    /// <summary>
    /// Creates the parameter set.
    /// </summary>
    /// <param name="dialect">The dialect the query was rendered for; it writes the LIKE values.</param>
    /// <param name="slots">The slots in index order.</param>
    internal TemplateParameters(ISqlDialect dialect, IReadOnlyList<ParameterSlot> slots)
    {
        Dialect = dialect;
        Slots = slots;

        var names = new List<string>();
        var indices = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (ParameterSlot slot in slots)
        {
            if (!indices.TryGetValue(slot.Name, out List<int>? list))
            {
                list = new List<int>();
                indices[slot.Name] = list;
                names.Add(slot.Name);
            }

            list.Add(slot.Index);
        }

        Names = names.AsReadOnly();
        _indicesByName = indices.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
        RenderedNames = slots.Select(slot => slot.SqlName).ToList().AsReadOnly();
    }

    /// <summary>The dialect the query was rendered for. It writes the LIKE values.</summary>
    internal ISqlDialect Dialect { get; }

    /// <summary>
    /// The distinct template-level parameter names, in the order each first appears in the template.
    /// </summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>
    /// The SQL parameters, one per slot, in index order. A parameter used in several forms has one
    /// slot for each form.
    /// </summary>
    public IReadOnlyList<ParameterSlot> Slots { get; }

    /// <summary>
    /// The names as they appear in the SQL text, in index order. A template parameter used both
    /// plainly and in a LIKE pattern has one rendered name for each form.
    /// </summary>
    public IReadOnlyList<string> RenderedNames { get; }

    /// <summary>
    /// Creates an empty set of values for one execution. Set each name, then bind.
    /// </summary>
    /// <returns>A new, empty value set.</returns>
    public ParameterValues New() => new(this);

    /// <summary>
    /// Finds the slots of a template-level name.
    /// </summary>
    /// <param name="name">The template-level name.</param>
    /// <returns>The slot indices of the name, or null when the template does not use it.</returns>
    internal int[]? SlotIndicesOf(string name) =>
        _indicesByName.TryGetValue(name, out int[]? indices) ? indices : null;
}
