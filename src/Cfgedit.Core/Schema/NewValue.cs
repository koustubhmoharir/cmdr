using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The value an add inserts, as <see cref="SchemaGuide.Skeleton"/> makes it. A scalar (or a default of any kind) has <see cref="Text"/>, its JSON
/// text. A container made from the schema has no text: the editor writes the empty container and then adds <see cref="Members"/> (an object's
/// required members, each a value of its own) so the add is one undo step. Members are empty for an array and for a text.
/// </summary>
/// <param name="Kind">The kind of the value.</param>
/// <param name="Text">The JSON text to insert, or null for a container built from <paramref name="Members"/>.</param>
/// <param name="Members">The members of an object to add after it is inserted, in the order of the schema's <c>required</c> lists.</param>
public sealed record NewValue(JsonValueKind Kind, string? Text, IReadOnlyList<(string Key, NewValue Value)> Members);
