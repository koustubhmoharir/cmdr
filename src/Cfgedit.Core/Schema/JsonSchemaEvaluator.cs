using Cfgedit.Core.Schema.Keywords;

namespace Cfgedit.Core.Schema;

/// <summary>Evaluates an instance against a <see cref="JsonSchemaSet"/>.</summary>
public static class JsonSchemaEvaluator
{
    /// <summary>The default budget of keyword evaluations in one call.</summary>
    public const int DefaultMaxKeywordEvaluations = 10_000_000;

    /// <summary>Evaluates the instance against the set's root schema. Every check runs and every failure is reported.</summary>
    /// <param name="schema">The compiled schema set.</param>
    /// <param name="instance">The value to check.</param>
    /// <param name="maxKeywordEvaluations">The most keywords one call may evaluate before it stops with a <see cref="SchemaLimitException"/>.</param>
    /// <returns>The outcome, with the errors.</returns>
    /// <exception cref="SchemaLimitException">
    /// The schema re-enters a schema place on the same value, the keyword budget is spent, or the nesting is too deep.
    /// </exception>
    /// <exception cref="CfgeditException">A keyword is malformed, a regular expression is invalid, or a reference names nothing.</exception>
    public static EvaluationResult Evaluate(JsonSchemaSet schema, Instance instance, int maxKeywordEvaluations = DefaultMaxKeywordEvaluations)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxKeywordEvaluations);

        var errors = new List<SchemaError>();
        bool valid = new EvaluationRun(maxKeywordEvaluations).Evaluate(schema.RootNode(), instance, JsonPath.Root, JsonPath.Root, errors);
        return new EvaluationResult(valid, errors);
    }
}

/// <summary>
/// One evaluation: the budget, the schema places entered on the current stack of values (for recursion), the resources entered on the
/// way to the current place (the dynamic scope), and the depth. A run is not reused.
/// </summary>
internal sealed class EvaluationRun
{
    // A schema nests about three places per level of the instance, and the parser caps instance depth at 256. This keeps the stack safe.
    private const int MaxDepth = 1024;

    private readonly int _maxSteps;
    private readonly HashSet<(SchemaNode Node, Instance Instance)> _active = [];
    private readonly List<SchemaLocation> _dynamicScope = [];
    private int _steps;
    private int _depth;
    private Uri? _currentBase;

    public EvaluationRun(int maxSteps)
    {
        _maxSteps = maxSteps;
    }

    /// <summary>
    /// The resources entered on the way to the place being evaluated, outermost first. A place is pushed when its base URI differs from the
    /// base of the place that called it, so entering a resource through <c>$ref</c> or a nested <c>$id</c> pushes it.
    /// <c>$dynamicRef</c> and <c>$recursiveRef</c> search it.
    /// </summary>
    public IReadOnlyList<SchemaLocation> DynamicScope => _dynamicScope;

    /// <summary>
    /// Evaluates a schema place against a value. The errors go to <paramref name="errors"/>. A place that is entered again on the same
    /// value, while it is still being evaluated, is a recursion that no instance can end, so it is a limit.
    /// </summary>
    /// <param name="annotations">
    /// The collector the caller wants this place's evaluated properties and items written to, or null. The caller merges it only when
    /// the place passed. A place with an <c>unevaluated*</c> keyword gets its own collector when the caller passes none.
    /// </param>
    public bool Evaluate(SchemaNode node, Instance instance, JsonPath path, JsonPath at, List<SchemaError> errors, Annotations? annotations = null)
    {
        if (node.Constant is bool constant)
        {
            if (constant)
            {
                return true;
            }

            errors.Add(new SchemaError(instance, at.ToString(), path.ToString(), node.Location.AbsoluteUri, "false", SchemaErrorDetail.None));
            return false;
        }

        IReadOnlyList<SchemaKeyword> keywords = node.Keywords;
        if (!_active.Add((node, instance)))
        {
            throw new SchemaLimitException("schema recursion at " + path);
        }

        if (_depth >= MaxDepth)
        {
            _active.Remove((node, instance));
            throw new SchemaLimitException("schema is nested too deeply at " + path);
        }

        Annotations? own = annotations ?? (node.NeedsAnnotations ? new Annotations() : null);

        // A place whose base URI differs from the one in force is inside a resource that was entered, so the resource is pushed.
        Uri? outerBase = _currentBase;
        bool entersResource = outerBase is null || node.Location.BaseUri != outerBase;
        if (entersResource)
        {
            _dynamicScope.Add(node.Location);
        }

        _currentBase = node.Location.BaseUri;
        _depth++;
        try
        {
            bool valid = true;
            foreach (SchemaKeyword keyword in keywords)
            {
                if (++_steps > _maxSteps)
                {
                    throw new SchemaLimitException("schema too complex");
                }

                if (!keyword.Evaluate(new Site(this, node, instance, path, at, errors, own)))
                {
                    valid = false;
                }
            }

            return valid;
        }
        finally
        {
            _depth--;
            _currentBase = outerBase;
            if (entersResource)
            {
                _dynamicScope.RemoveAt(_dynamicScope.Count - 1);
            }

            _active.Remove((node, instance));
        }
    }
}

/// <summary>
/// What a keyword sees while it runs: its schema place, the value, the two paths, the list its errors go to, and the annotation collector of
/// the place (null when nothing reads it).
/// </summary>
internal readonly struct Site
{
    /// <summary>Creates the site.</summary>
    public Site(EvaluationRun run, SchemaNode node, Instance instance, JsonPath path, JsonPath at, List<SchemaError> errors, Annotations? annotations)
    {
        Run = run;
        Node = node;
        Instance = instance;
        Path = path;
        At = at;
        Errors = errors;
        Annotations = annotations;
    }

    /// <summary>The run, for evaluating subschemas.</summary>
    public EvaluationRun Run { get; }

    /// <summary>The schema place whose keyword is running.</summary>
    public SchemaNode Node { get; }

    /// <summary>The value the keyword checks.</summary>
    public Instance Instance { get; }

    /// <summary>The evaluation path of the schema place: the keywords that led to it.</summary>
    public JsonPath Path { get; }

    /// <summary>The instance location of the value.</summary>
    public JsonPath At { get; }

    /// <summary>The list that errors are added to.</summary>
    public List<SchemaError> Errors { get; }

    /// <summary>The collector of the place, or null when no unevaluated keyword reads it.</summary>
    public Annotations? Annotations { get; }

    /// <summary>
    /// Applies a subschema to the same value (<c>$ref</c>, <c>allOf</c> and the like). Its errors go to <see cref="Errors"/>, and its evaluated
    /// properties and items are merged into this place's collector when it passes.
    /// </summary>
    public bool Apply(SchemaNode node, JsonPath path)
    {
        Annotations? child = Annotations is null ? null : new Annotations();
        if (!Run.Evaluate(node, Instance, path, At, Errors, child))
        {
            return false;
        }

        Merge(child);
        return true;
    }

    /// <summary>Merges a passing child's collector into this place's collector. Does nothing when either is null.</summary>
    public void Merge(Annotations? child)
    {
        if (child is not null && Annotations is not null)
        {
            Annotations.Merge(child);
        }
    }

    /// <summary>Reports a failure of <paramref name="keyword"/> with its detail, and returns false.</summary>
    public bool Fail(SchemaKeyword keyword, SchemaErrorDetail detail) => Fail(keyword.Name, detail);

    /// <summary>
    /// Reports a failure under <paramref name="name"/>, a keyword of this schema place that the failing check stands for (<c>minContains</c>
    /// for a <c>contains</c> that has too few matches), with its detail, and returns false.
    /// </summary>
    public bool Fail(string name, SchemaErrorDetail detail)
    {
        Report(name, detail, SchemaSeverity.Error);
        return false;
    }

    /// <summary>Reports a failure of <paramref name="keyword"/> with no detail, and returns false.</summary>
    public bool Fail(SchemaKeyword keyword) => Fail(keyword, SchemaErrorDetail.None);

    /// <summary>
    /// Reports a warning for <paramref name="keyword"/>: a diagnostic that does not make the instance invalid. Returns true, so the keyword passes.
    /// </summary>
    public bool Warn(SchemaKeyword keyword, SchemaErrorDetail detail)
    {
        Report(keyword.Name, detail, SchemaSeverity.Warning);
        return true;
    }

    private void Report(string name, SchemaErrorDetail detail, SchemaSeverity severity) =>
        Errors.Add(new SchemaError(
            Instance,
            At.ToString(),
            Path.Child(name).ToString(),
            Node.Location.KeywordUri(name),
            name,
            detail,
            severity,
            CustomMessage()));

    // The string errorMessage of the subschema whose keyword is running, or null. A boolean schema has no members, so it has none.
    private string? CustomMessage() =>
        Node.Location.Json.TryGetMember("errorMessage", out Instance? message) && message.Kind == InstanceKind.String ? message.String : null;
}
