using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>The state of a document's schema.</summary>
public enum DocumentSchemaState
{
    /// <summary>The file has no schema.</summary>
    None,

    /// <summary>The schema is loaded and compiled, and validation runs.</summary>
    Ready,

    /// <summary>The schema cannot be loaded or compiled, or failed while checking. <see cref="DocumentSchema.Message"/> says why.</summary>
    Failed,

    /// <summary>The schema is remote and is not fetched (until S6). <see cref="DocumentSchema.Message"/> says so.</summary>
    Unavailable,
}

/// <summary>
/// The outcome of validating a document against its schema.
/// </summary>
/// <param name="Diagnostics">The diagnostics, in document order. Empty when there is no schema, the schema failed, or the format has no instance view.</param>
/// <param name="Warnings">The schema's own warnings (a skipped keyword, an untranslatable pattern), as known after the check.</param>
/// <param name="Failure">The failure of the schema, when its state is Failed; otherwise null.</param>
public sealed record SchemaValidation(IReadOnlyList<SchemaDiagnostic> Diagnostics, IReadOnlyList<SchemaWarning> Warnings, CfgeditException? Failure)
{
    /// <summary>
    /// The 1-based line and column where a diagnostic starts: its part's start on its node, else the node's start, else the start of the document.
    /// </summary>
    /// <param name="document">The document the diagnostic was made for.</param>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (int Line, int Column) PositionOf(ConfigDocument document, SchemaDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(diagnostic);
        int offset = document.Root.Start;
        DocNode? node = diagnostic.Node is null ? null : document.Resolve(diagnostic.Node);
        if (node is not null)
        {
            offset = node.Start;
            if (diagnostic.Part is { } part && node.Parts.FirstOrDefault(item => item.Kind == part) is { } docPart)
            {
                offset = docPart.Start;
            }
        }

        var position = document.Source.GetPosition(offset);
        return (position.Line, position.Column);
    }
}

/// <summary>
/// A document's schema: the choice that named it, the compiled schema when it is Ready, and what went wrong otherwise. Loading never throws, and
/// validating never throws for a schema or a document: a failure makes the state Failed.
/// </summary>
public sealed class DocumentSchema
{
    private const string RemoteReason = "remote schemas are not fetched yet";

    private readonly JsonSchemaSet? _set;

    private DocumentSchema(SchemaChoice choice, DocumentSchemaState state, JsonSchemaSet? set, string? message, CfgeditException? failure)
    {
        Choice = choice;
        State = state;
        _set = set;
        Message = message;
        Failure = failure;
    }

    /// <summary>The choice that named this schema.</summary>
    public SchemaChoice Choice { get; }

    /// <summary>The state.</summary>
    public DocumentSchemaState State { get; private set; }

    /// <summary>For Failed and Unavailable, why. For Failed, the message of <see cref="Failure"/>, with its position when it has one.</summary>
    public string? Message { get; private set; }

    /// <summary>The failure, when the state is Failed (from loading or from checking). Its <see cref="CfgeditException.Path"/> is the schema's URI.</summary>
    public CfgeditException? Failure { get; private set; }

    /// <summary>
    /// Loads the schema of a choice. A choice with no URI is None. A remote URI (<c>http</c> or <c>https</c>) that no source has is Unavailable: it is
    /// not fetched, so it is decided here, before any load is tried. A file that does not exist, or a schema that does not load or compile, is Failed.
    /// </summary>
    /// <param name="choice">The choice.</param>
    /// <param name="resolver">Where the schema documents come from. The same resolver serves every document of a session.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static DocumentSchema Load(SchemaChoice choice, SchemaResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(resolver);
        if (choice.Uri is not { } uri)
        {
            return new DocumentSchema(choice, DocumentSchemaState.None, null, null, null);
        }

        try
        {
            if (uri.Scheme is "http" or "https")
            {
                // The embedded documents are served (the settings schema, the meta-schemas). Any other remote URI is not fetched.
                if (resolver.TryLoad(uri) is null)
                {
                    return new DocumentSchema(choice, DocumentSchemaState.Unavailable, null, RemoteReason, null);
                }
            }
            else if (uri.IsFile)
            {
                if (Directory.Exists(uri.LocalPath))
                {
                    return Failed(choice, new CfgeditException("the file is a folder, not a schema") { Path = uri.AbsoluteUri });
                }

                if (!File.Exists(uri.LocalPath))
                {
                    return Failed(choice, new CfgeditException("the file does not exist") { Path = uri.AbsoluteUri });
                }
            }

            return new DocumentSchema(choice, DocumentSchemaState.Ready, JsonSchemaSet.Load(uri, resolver), null, null);
        }
        catch (CfgeditException ex)
        {
            return Failed(choice, ex);
        }
    }

    /// <summary>
    /// Checks a document. Ready: the instance view is evaluated and the diagnostics placed on the tree; a format with no instance view has none.
    /// Failed: the failure is returned again. None and Unavailable: nothing is checked. A failure while checking (a lazy compile error, a schema
    /// limit) makes the state Failed, and the result carries it.
    /// </summary>
    /// <param name="document">The document to check.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public SchemaValidation Validate(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (State == DocumentSchemaState.Failed)
        {
            return new SchemaValidation([], [], Failure);
        }

        if (State != DocumentSchemaState.Ready || _set is null)
        {
            return new SchemaValidation([], [], null);
        }

        Instance? root = WithoutReference(InstanceView.FromDocument(document));
        try
        {
            if (root is null)
            {
                return new SchemaValidation([], _set.Warnings.ToList(), null);
            }

            EvaluationResult result = JsonSchemaEvaluator.Evaluate(_set, root);
            return new SchemaValidation(SchemaDiagnostics.From(result, root), _set.Warnings.ToList(), null);
        }
        catch (SchemaLimitException ex)
        {
            // A limit depends on the document as much as on the schema, so it fails this check only: the next document is checked again.
            return new SchemaValidation([], _set.Warnings.ToList(), ex);
        }
        catch (CfgeditException ex)
        {
            State = DocumentSchemaState.Failed;
            Message = MessageOf(ex);
            Failure = ex;
            return new SchemaValidation([], _set.Warnings.ToList(), ex);
        }
    }

    /// <summary>
    /// The guide of a document: what the schema says about a place in it (help, the children it suggests, the value an add inserts). Null
    /// unless the state is Ready and the format has an instance view. The guide reads the document's current instance, so a guide is
    /// made again after each edit.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public SchemaGuide? Guide(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (State != DocumentSchemaState.Ready || _set is null)
        {
            return null;
        }

        Instance? root = WithoutReference(InstanceView.FromDocument(document));
        return root is null ? null : new SchemaGuide(_set, root);
    }

    /// <summary>
    /// The root without its top-level <c>$schema</c> members whose value is a string. Such a member is the file's reference to its schema (the
    /// VS Code convention), not data, so a schema with <c>additionalProperties: false</c> does not report it.
    /// </summary>
    private static Instance? WithoutReference(Instance? root)
    {
        if (root is null || root.Kind != InstanceKind.Object
            || !root.Members.Any(member => member.Key == "$schema" && member.Value.Kind == InstanceKind.String))
        {
            return root;
        }

        List<InstanceMember> members = root.Members
            .Where(member => !(member.Key == "$schema" && member.Value.Kind == InstanceKind.String))
            .ToList();
        return Instance.CreateObject(members, root.Node, root.Start, root.End);
    }

    private static DocumentSchema Failed(SchemaChoice choice, CfgeditException failure) =>
        new(choice, DocumentSchemaState.Failed, null, MessageOf(failure), failure);

    private static string MessageOf(CfgeditException failure) =>
        failure.Line is int line ? $"{failure.Message} at {line}:{failure.Column ?? 1}" : failure.Message;
}
