namespace Cfgedit.Core.Schema.Keywords;

/// <summary>
/// The deprecation of a schema object: <c>deprecated: true</c> (2019-09 and later, with the meta-data vocabulary active) and the VS Code
/// <c>deprecationMessage</c> (any dialect). One keyword stands for both, so a node has one even when it has both. It adds a warning wherever
/// the subschema is applied to a value, and the warning is dropped with a failed branch like any other.
/// </summary>
internal sealed class DeprecatedKeyword : SchemaKeyword
{
    private readonly string? _message;

    private DeprecatedKeyword(string name, string? message) : base(name)
    {
        _message = message;
    }

    /// <summary>
    /// The keyword of a schema object, or null when it is not deprecated. The name is <c>deprecated</c> when the flag is set, and
    /// <c>deprecationMessage</c> when only the message is there.
    /// </summary>
    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        bool flagged = context.IsModern
            && (context.Location.Vocabularies & Vocabularies.MetaData) != 0
            && value.TryGetMember("deprecated", out Instance? flag)
            && flag.Kind == InstanceKind.Boolean
            && flag.Boolean;
        string? message = value.TryGetMember("deprecationMessage", out Instance? text) && text.Kind == InstanceKind.String ? text.String : null;
        if (!flagged && message is null)
        {
            return null;
        }

        return new DeprecatedKeyword(flagged ? "deprecated" : "deprecationMessage", message);
    }

    public override bool Evaluate(Site site) => site.Warn(this, new SchemaErrorDetail { Message = _message });
}
