namespace Dbx.Core.Schema;

/// <summary>
/// Dictionary indexes of named items by schema and name, by name alone and by schema, so that every lookup is a hash lookup.
/// Names match ignoring case. Where several items match ignoring case, the one whose names match exactly wins; with none exact,
/// the lookup finds nothing unless exactly one item matches.
/// </summary>
/// <typeparam name="T">The kind of item; its schema and name are given by functions.</typeparam>
internal sealed class NameIndex<T>
    where T : class
{
    private readonly Func<T, string> schemaOf;
    private readonly Func<T, string> nameOf;
    private readonly Dictionary<(string Schema, string Name), List<T>> byPair = new(new PairComparer());
    private readonly Dictionary<string, List<T>> byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<T>> bySchema = new(StringComparer.Ordinal);

    /// <summary>Indexes the items. Items keep no order in the indexes; <see cref="InSchema"/> returns them in the given order.</summary>
    /// <param name="items">The items to index.</param>
    /// <param name="schemaOf">The schema of an item.</param>
    /// <param name="nameOf">The name of an item.</param>
    public NameIndex(IEnumerable<T> items, Func<T, string> schemaOf, Func<T, string> nameOf)
    {
        this.schemaOf = schemaOf;
        this.nameOf = nameOf;
        foreach (T item in items)
        {
            Add(byPair, (schemaOf(item), nameOf(item)), item);
            Add(byName, nameOf(item), item);
            Add(bySchema, schemaOf(item), item);
        }
    }

    /// <summary>The items of a schema, matched exactly, in the order they were given.</summary>
    /// <param name="schema">The schema's exact name, as returned by a schema lookup.</param>
    public IReadOnlyList<T> InSchema(string schema)
    {
        if (bySchema.TryGetValue(schema, out List<T>? items))
        {
            return items;
        }

        return [];
    }

    /// <summary>The item with the given schema and name; see the class remarks for how case is matched.</summary>
    /// <param name="schema">The schema's name.</param>
    /// <param name="name">The item's name.</param>
    /// <returns>The item, or null when none matches or the match is ambiguous.</returns>
    public T? Find(string schema, string name)
    {
        return Choose(
            byPair.GetValueOrDefault((schema, name)),
            item => string.Equals(schemaOf(item), schema, StringComparison.Ordinal) && string.Equals(nameOf(item), name, StringComparison.Ordinal));
    }

    /// <summary>The item with the given name in any schema, for a name that is not qualified.</summary>
    /// <param name="name">The item's name.</param>
    /// <returns>The item whose name matches exactly, else the only item whose name matches ignoring case; null otherwise.</returns>
    public T? FindAnySchema(string name)
    {
        return Choose(byName.GetValueOrDefault(name), item => string.Equals(nameOf(item), name, StringComparison.Ordinal));
    }

    /// <summary>
    /// The item for a name that is not qualified: first in each schema of the search path, in path order, then in any schema where
    /// the name is unique (see <see cref="FindAnySchema"/>).
    /// </summary>
    /// <param name="searchPath">The schemas in search order.</param>
    /// <param name="name">The item's name.</param>
    /// <returns>The item, or null when none matches or the fallback is ambiguous.</returns>
    public T? Resolve(IReadOnlyList<string> searchPath, string name)
    {
        foreach (string schema in searchPath)
        {
            T? found = Find(schema, name);
            if (found is not null)
            {
                return found;
            }
        }

        return FindAnySchema(name);
    }

    // The one exact match when exactly one exists; none when several do; otherwise the single candidate, if there is exactly one.
    private static T? Choose(List<T>? candidates, Func<T, bool> isExact)
    {
        if (candidates is null)
        {
            return null;
        }

        T? exact = null;
        int exactCount = 0;
        foreach (T candidate in candidates)
        {
            if (isExact(candidate))
            {
                exact = candidate;
                exactCount++;
            }
        }

        if (exactCount > 0)
        {
            return exactCount == 1 ? exact : null;
        }

        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static void Add<TKey>(Dictionary<TKey, List<T>> index, TKey key, T item)
        where TKey : notnull
    {
        if (!index.TryGetValue(key, out List<T>? list))
        {
            list = [];
            index[key] = list;
        }

        list.Add(item);
    }

    // Pairs of names compare ignoring case, as the name index does.
    private sealed class PairComparer : IEqualityComparer<(string Schema, string Name)>
    {
        public bool Equals((string Schema, string Name) x, (string Schema, string Name) y) =>
            string.Equals(x.Schema, y.Schema, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Schema, string Name) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Schema), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name));
    }
}
