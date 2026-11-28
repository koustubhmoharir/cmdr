using System.Diagnostics.CodeAnalysis;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>The kinds of JSON value an <see cref="Instance"/> can be.</summary>
public enum InstanceKind
{
    /// <summary>An object. Its <see cref="Instance.Members"/> are its members, in document order.</summary>
    Object,

    /// <summary>An array. Its <see cref="Instance.Items"/> are its items, in document order.</summary>
    Array,

    /// <summary>A string, decoded.</summary>
    String,

    /// <summary>A number, exact. Its source text is <see cref="Instance.NumberText"/>.</summary>
    Number,

    /// <summary>A boolean.</summary>
    Boolean,

    /// <summary><c>null</c>.</summary>
    Null,
}

/// <summary>
/// A member of an object instance: its decoded key, its value, and where it came from. <see cref="IsDuplicate"/> is true when
/// the key occurs earlier in the same object.
/// </summary>
/// <param name="Key">The decoded key.</param>
/// <param name="Value">The member's value.</param>
/// <param name="Node">The path of the member's node in the document tree.</param>
/// <param name="KeyStart">The offset of the key's first character in the source, its quote included.</param>
/// <param name="KeyEnd">The offset just after the key in the source.</param>
/// <param name="IsDuplicate">True when an earlier member of the same object has the same key.</param>
public sealed record InstanceMember(string Key, Instance Value, NodePath? Node, int KeyStart, int KeyEnd, bool IsDuplicate);

/// <summary>
/// A JSON value for schema validation. An instance is immutable. It has the <see cref="NodePath"/> of the document node it came
/// from, so that a diagnostic can be shown on the same row the tree shows. Create one with <see cref="InstanceView.FromDocument"/>;
/// the factory methods build one directly, for tests and for code that has no document.
/// </summary>
/// <remarks>
/// Only the property that matches <see cref="Kind"/> carries data: <see cref="Members"/> for an object, <see cref="Items"/> for an
/// array, and so on. The others are empty, zero or null.
/// </remarks>
public sealed class Instance
{
    // An object with at most this many members is searched by a scan. A larger one gets a dictionary on the first lookup.
    private const int LinearLookupLimit = 8;

    private static readonly IReadOnlyList<InstanceMember> NoMembers = [];
    private static readonly IReadOnlyList<Instance> NoItems = [];

    private Dictionary<string, Instance>? _lastByKey;

    internal Instance(
        InstanceKind kind,
        IReadOnlyList<InstanceMember> members,
        IReadOnlyList<Instance> items,
        string? text,
        JsonNumber number,
        string? numberText,
        bool boolean,
        NodePath? node,
        int start,
        int end)
    {
        Kind = kind;
        Members = members;
        Items = items;
        String = text;
        Number = number;
        NumberText = numberText;
        Boolean = boolean;
        Node = node;
        Start = start;
        End = end;
    }

    /// <summary>The kind of value.</summary>
    public InstanceKind Kind { get; }

    /// <summary>The members of an object, every one in document order, duplicates included. Empty for any other kind.</summary>
    public IReadOnlyList<InstanceMember> Members { get; }

    /// <summary>The items of an array, in order. Empty for any other kind.</summary>
    public IReadOnlyList<Instance> Items { get; }

    /// <summary>The decoded value of a string. Null for any other kind.</summary>
    public string? String { get; }

    /// <summary>The value of a number. Zero for any other kind.</summary>
    public JsonNumber Number { get; }

    /// <summary>The source text of a number, as written (for the draft-04 integer rule and for messages). Null for any other kind.</summary>
    public string? NumberText { get; }

    /// <summary>The value of a boolean. False for any other kind.</summary>
    public bool Boolean { get; }

    /// <summary>The path of the document node this value came from. Null when the instance was built without a document.</summary>
    public NodePath? Node { get; }

    /// <summary>The offset of the first character of the node in the source, as the document tree gives it.</summary>
    /// <remarks>
    /// For a member this is the offset of the key, because the member's node spans its key and its value. The key's own span is
    /// <see cref="InstanceMember.KeyStart"/> and <see cref="InstanceMember.KeyEnd"/>.
    /// </remarks>
    public int Start { get; }

    /// <summary>The offset just after the node's last character in the source.</summary>
    public int End { get; }

    /// <summary>
    /// Looks up a member by key. When the key occurs more than once, the last member with it is the one returned, as
    /// System.Text.Json and JavaScript read the object. Returns false for a key that is absent, and for any kind but an object.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    public bool TryGetMember(string key, [MaybeNullWhen(false)] out Instance value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Kind != InstanceKind.Object)
        {
            value = default!;
            return false;
        }

        if (Members.Count <= LinearLookupLimit)
        {
            for (int index = Members.Count - 1; index >= 0; index--)
            {
                if (Members[index].Key == key)
                {
                    value = Members[index].Value;
                    return true;
                }
            }

            value = default!;
            return false;
        }

        _lastByKey ??= BuildLastByKey(Members);
        return _lastByKey.TryGetValue(key, out value);
    }

    /// <summary>The distinct keys of an object, in the order each key first occurs. Empty for any other kind.</summary>
    public IEnumerable<string> Keys
    {
        get
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (InstanceMember member in Members)
            {
                if (seen.Add(member.Key))
                {
                    yield return member.Key;
                }
            }
        }
    }

    /// <summary>
    /// JSON equality. The kinds must match. A number is equal when its exact value is (so <c>1</c> and <c>1.0</c> are equal, and
    /// <see cref="JsonNumber.NaN"/> is equal to itself). A string is equal ordinally. An object is equal when it has the same set
    /// of distinct keys and each key's last member is equal; the order of its members does not matter. An array is equal when it
    /// has the same length and its items are pairwise equal, in order.
    /// </summary>
    /// <remarks>
    /// The recursion follows the instance's depth, and the parser caps that depth at
    /// <see cref="Cfgedit.Core.Json.JsonDocument.MaxDepth"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    public static bool JsonEquals(Instance a, Instance b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Kind != b.Kind)
        {
            return false;
        }

        switch (a.Kind)
        {
            case InstanceKind.Object:
                return ObjectsEqual(a, b);
            case InstanceKind.Array:
                if (a.Items.Count != b.Items.Count)
                {
                    return false;
                }

                for (int index = 0; index < a.Items.Count; index++)
                {
                    if (!JsonEquals(a.Items[index], b.Items[index]))
                    {
                        return false;
                    }
                }

                return true;
            case InstanceKind.String:
                return string.Equals(a.String, b.String, StringComparison.Ordinal);
            case InstanceKind.Number:
                return a.Number.Equals(b.Number);
            case InstanceKind.Boolean:
                return a.Boolean == b.Boolean;
            default:
                return true;
        }
    }

    private static bool ObjectsEqual(Instance a, Instance b)
    {
        int distinctInA = 0;
        foreach (string key in a.Keys)
        {
            distinctInA++;
            if (!b.TryGetMember(key, out Instance? valueInB) || !a.TryGetMember(key, out Instance? valueInA))
            {
                return false;
            }

            if (!JsonEquals(valueInA, valueInB))
            {
                return false;
            }
        }

        // Every key of a is in b, so the two sets are equal when b has no more distinct keys.
        return distinctInA == b.Keys.Count();
    }

    private static Dictionary<string, Instance> BuildLastByKey(IReadOnlyList<InstanceMember> members)
    {
        var lastByKey = new Dictionary<string, Instance>(members.Count, StringComparer.Ordinal);
        foreach (InstanceMember member in members)
        {
            lastByKey[member.Key] = member.Value;
        }

        return lastByKey;
    }

    // ----- Factories, for tests and for code that has no document -----

    /// <summary>Creates an object instance from its members, which are kept in the order given.</summary>
    internal static Instance CreateObject(IReadOnlyList<InstanceMember> members, NodePath? node = null, int start = 0, int end = 0)
    {
        ArgumentNullException.ThrowIfNull(members);
        return new Instance(InstanceKind.Object, members.ToArray(), NoItems, null, default, null, false, node, start, end);
    }

    /// <summary>Creates an array instance from its items.</summary>
    internal static Instance CreateArray(IReadOnlyList<Instance> items, NodePath? node = null, int start = 0, int end = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new Instance(InstanceKind.Array, NoMembers, items.ToArray(), null, default, null, false, node, start, end);
    }

    /// <summary>Creates a string instance with a decoded value.</summary>
    internal static Instance CreateString(string value, NodePath? node = null, int start = 0, int end = 0)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Instance(InstanceKind.String, NoMembers, NoItems, value, default, null, false, node, start, end);
    }

    /// <summary>Creates a number instance from its source text. The text must be a number that <see cref="JsonNumber.TryParse"/> accepts.</summary>
    /// <exception cref="ArgumentException">The text is not a number.</exception>
    internal static Instance CreateNumber(string text, NodePath? node = null, int start = 0, int end = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!JsonNumber.TryParse(text, out JsonNumber number))
        {
            throw new ArgumentException("Not a number: " + text, nameof(text));
        }

        return new Instance(InstanceKind.Number, NoMembers, NoItems, null, number, text, false, node, start, end);
    }

    /// <summary>
    /// Creates a number instance from a value that is already exact, with the source text it was read from (for the draft-04 integer rule and
    /// for messages). Used for YAML and TOML numbers, whose spellings <see cref="JsonNumber.TryParse"/> does not take (<c>0o17</c>, <c>.inf</c>).
    /// </summary>
    internal static Instance CreateNumber(JsonNumber number, string text, NodePath? node = null, int start = 0, int end = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Instance(InstanceKind.Number, NoMembers, NoItems, null, number, text, false, node, start, end);
    }

    /// <summary>Creates a boolean instance.</summary>
    internal static Instance CreateBoolean(bool value, NodePath? node = null, int start = 0, int end = 0)
    {
        return new Instance(InstanceKind.Boolean, NoMembers, NoItems, null, default, null, value, node, start, end);
    }

    /// <summary>Creates a <c>null</c> instance.</summary>
    internal static Instance CreateNull(NodePath? node = null, int start = 0, int end = 0)
    {
        return new Instance(InstanceKind.Null, NoMembers, NoItems, null, default, null, false, node, start, end);
    }
}
