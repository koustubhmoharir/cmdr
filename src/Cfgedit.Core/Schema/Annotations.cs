namespace Cfgedit.Core.Schema;

/// <summary>
/// What a schema evaluation of one value has evaluated, for <c>unevaluatedProperties</c> and <c>unevaluatedItems</c>: the property
/// names, the item indexes, and whether all of either were. A collector exists only when some unevaluated keyword needs it (in the node
/// itself, or above it), so draft-04 to draft-07 never create one. A subschema that fails contributes nothing: applicators merge a
/// child's collector only when the child passed.
/// </summary>
internal sealed class Annotations
{
    private HashSet<string>? _properties;
    private HashSet<int>? _items;
    private bool _allProperties;
    private bool _allItems;
    private int _prefix;

    /// <summary>Records that the property with this name was evaluated.</summary>
    public void AddProperty(string name) => (_properties ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);

    /// <summary>Records that every property was evaluated (an <c>additionalProperties</c> schema, or an unevaluated keyword).</summary>
    public void AddAllProperties() => _allProperties = true;

    /// <summary>Records that every item was evaluated (an <c>items</c> schema, an <c>additionalItems</c> that applied, or an unevaluated keyword).</summary>
    public void AddAllItems() => _allItems = true;

    /// <summary>Records that the items before <paramref name="count"/> were evaluated (a tuple or <c>prefixItems</c>).</summary>
    public void AddPrefix(int count)
    {
        if (count > _prefix)
        {
            _prefix = count;
        }
    }

    /// <summary>Records that the item at <paramref name="index"/> was evaluated (a <c>contains</c> match).</summary>
    public void AddItem(int index) => (_items ??= []).Add(index);

    /// <summary>True when the property was evaluated.</summary>
    public bool HasProperty(string name) => _allProperties || (_properties is not null && _properties.Contains(name));

    /// <summary>True when the item at <paramref name="index"/> was evaluated.</summary>
    public bool HasItem(int index) => _allItems || index < _prefix || (_items is not null && _items.Contains(index));

    /// <summary>Adds everything another collector evaluated, for a passing subschema on the same value.</summary>
    public void Merge(Annotations other)
    {
        if (other._properties is not null)
        {
            _properties ??= new HashSet<string>(StringComparer.Ordinal);
            _properties.UnionWith(other._properties);
        }

        if (other._items is not null)
        {
            _items ??= [];
            _items.UnionWith(other._items);
        }

        _allProperties |= other._allProperties;
        _allItems |= other._allItems;
        AddPrefix(other._prefix);
    }
}
