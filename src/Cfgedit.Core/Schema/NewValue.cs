using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The value an add inserts, as <see cref="SchemaGuide.Skeleton"/> makes it. A scalar has <see cref="Text"/>, its JSON text. A container has no
/// text: the editor writes the empty container and then adds <see cref="Members"/> one by one, so the add is one undo step. An object's members
/// have their names as keys; an array's items have a null key, in order. A container is made from the schema's required members, or from a
/// default, const or enum value that is an object or an array (its members or items, recursively).
/// </summary>
/// <param name="Kind">The kind of the value.</param>
/// <param name="Text">The JSON text to insert, or null for a container.</param>
/// <param name="Members">The members of an object, or the items of an array, to add after the container, in order.</param>
public sealed record NewValue(JsonValueKind Kind, string? Text, IReadOnlyList<(string? Key, NewValue Value)> Members);
