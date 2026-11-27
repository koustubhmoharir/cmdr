using Cfgedit.Core.Model;

namespace Cfgedit.Tui;

/// <summary>
/// The rows of the type menu (<c>t</c>): the kinds the schema allows first, in the menu's usual order, then a separator row, then the other
/// kinds in the same order. Without a schema every kind is allowed, so there is no separator and the menu is as it always was. Pure: no
/// Terminal.Gui types.
/// </summary>
internal static class TypeMenu
{
    /// <summary>
    /// The rows in menu order. A null row is the separator: it is there only when both groups have a kind, so the menu never starts or ends
    /// with one.
    /// </summary>
    /// <param name="usual">The kinds in the menu's usual order. Each kind at most once.</param>
    /// <param name="allowed">The kinds the schema allows at the value's place. Kinds not in <paramref name="usual"/> are ignored.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<JsonValueKind?> Order(IReadOnlyList<JsonValueKind> usual, IReadOnlyCollection<JsonValueKind> allowed)
    {
        ArgumentNullException.ThrowIfNull(usual);
        ArgumentNullException.ThrowIfNull(allowed);
        List<JsonValueKind> first = usual.Where(allowed.Contains).ToList();
        List<JsonValueKind> others = usual.Where(kind => !allowed.Contains(kind)).ToList();
        var rows = new List<JsonValueKind?>(first.Select(kind => (JsonValueKind?)kind));
        if (first.Count > 0 && others.Count > 0)
        {
            rows.Add(null);
        }

        rows.AddRange(others.Select(kind => (JsonValueKind?)kind));
        return rows;
    }
}
