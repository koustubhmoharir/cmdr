using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// One message the editor shows for a schema check. It sits on a tree node: <see cref="Part"/> is <see cref="PartKind.Key"/> for a member's
/// name (a disallowed property, a duplicate key), <see cref="PartKind.Value"/> for a scalar's value, and null for a container's row or
/// for a check on the object as a whole (<c>required</c>).
/// </summary>
/// <param name="Node">The tree node, or null when the instance was built without a document.</param>
/// <param name="Part">Which part of the node the message is about, or null for the row.</param>
/// <param name="Severity">Error for a failed check, warning for a diagnostic that does not make the document invalid.</param>
/// <param name="Message">The text, from <see cref="SchemaMessages.Text"/>, or the duplicate-key or deprecation wording.</param>
/// <param name="InstanceLocation">The JSON pointer of the value the message is about; for a member, the member's pointer.</param>
/// <param name="KeywordLocation">The evaluation path of the failed keyword, as <see cref="SchemaError.KeywordLocation"/>. Empty for a duplicate key, which no keyword reports.</param>
/// <param name="AttributeIndex">
/// For an XML attribute's name or value (<see cref="PartKind.AttributeName"/>, <see cref="PartKind.AttributeValue"/>): the attribute's index on its
/// element, since an element has one part of each kind per attribute. -1 for every other part, and for a JSON diagnostic.
/// </param>
public sealed record SchemaDiagnostic(
    NodePath? Node,
    PartKind? Part,
    SchemaSeverity Severity,
    string Message,
    string InstanceLocation,
    string KeywordLocation,
    int AttributeIndex = -1);
