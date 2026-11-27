namespace Cfgedit.Core.Schema;

/// <summary>
/// One failed check. Its locations follow the JSON Schema output format: <see cref="InstanceLocation"/> names the value that
/// failed, <see cref="KeywordLocation"/> the path of keywords that led to the failing one, and
/// <see cref="AbsoluteKeywordLocation"/> the keyword's place in its schema document.
/// </summary>
/// <param name="Instance">The value the check ran on. For a property name (<c>propertyNames</c>) it is the name as a string.</param>
/// <param name="InstanceLocation">The JSON pointer of the value in the instance, <c>""</c> for the root. For a property name it is the
/// location of the object that has the name.</param>
/// <param name="KeywordLocation">The evaluation path: the keywords and tokens walked from the root schema to the failing keyword, through
/// <c>$ref</c> as a keyword, for example <c>/properties/a/$ref/minimum</c>.</param>
/// <param name="AbsoluteKeywordLocation">The URI of the failing keyword in its document: the document's URI with the keyword's JSON pointer as
/// the fragment. A keyword that is the schema itself (a boolean <c>false</c>) has the schema's pointer.</param>
/// <param name="Keyword">The keyword that failed: its name, or <c>false</c> for a boolean schema that rejects every value.</param>
/// <param name="Detail">The data a message needs.</param>
/// <param name="Severity">
/// <see cref="SchemaSeverity.Error"/> for a failed check that makes the instance invalid, <see cref="SchemaSeverity.Warning"/> for a
/// diagnostic that does not (a format that is only annotated, a <c>multipleOf</c> too large to check). Warnings are in <see cref="EvaluationResult.Errors"/>.
/// </param>
/// <param name="CustomMessage">
/// The string <c>errorMessage</c> (a VS Code extension) of the subschema that raised this error, when it has one. It replaces the generated
/// text of the error. Null otherwise.
/// </param>
public sealed record SchemaError(
    Instance Instance,
    string InstanceLocation,
    string KeywordLocation,
    Uri AbsoluteKeywordLocation,
    string Keyword,
    SchemaErrorDetail Detail,
    SchemaSeverity Severity = SchemaSeverity.Error,
    string? CustomMessage = null)
{
    /// <summary>A plain one-line dump, for tests and logs. Messages are a later task.</summary>
    public override string ToString() => $"{InstanceLocation} [{KeywordLocation}] {Keyword}";
}

/// <summary>
/// The data a message for a <see cref="SchemaError"/> needs. Every field has an empty or null default, and each keyword sets the
/// fields it has data for.
/// </summary>
public sealed record SchemaErrorDetail
{
    /// <summary>A detail with no data.</summary>
    public static SchemaErrorDetail None { get; } = new();

    /// <summary>
    /// The limit or pattern the keyword compares against, as text: the bound of <c>minimum</c> or <c>maxLength</c>, the divisor of
    /// <c>multipleOf</c>, the pattern of <c>pattern</c>, the tuple length of <c>additionalItems</c>. Null when there is none.
    /// </summary>
    public string? Limit { get; init; }

    /// <summary>
    /// The names the keyword reports: the missing names of <c>required</c> and of a property dependency, the disallowed names of
    /// <c>additionalProperties</c>, and the allowed type names of <c>type</c>. For <c>uniqueItems</c> it holds the two equal item
    /// indexes, the earlier first (<c>"2"</c>, <c>"5"</c>). Empty when there are none.
    /// </summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>The values an <c>enum</c> or <c>const</c> allows. Empty when the keyword has no such list.</summary>
    public IReadOnlyList<Instance> Allowed { get; init; } = [];

    /// <summary>
    /// For <c>anyOf</c> and <c>oneOf</c>: the errors of each branch, in schema order, each branch's own list. A branch that passed has
    /// a list of its warnings only (empty when it has none). Empty for other keywords. A failing <c>anyOf</c> stops at its first passing
    /// branch, so its list is shorter than the branch count only when it passed (and then it reports only the warnings of that branch).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<SchemaError>> Branches { get; init; } = [];

    /// <summary>For <c>oneOf</c>: the indexes of the branches that passed. Two or more is the failure; empty is "none passed".</summary>
    public IReadOnlyList<int> ValidBranches { get; init; } = [];

    /// <summary>For <c>format</c>: the format's name, as the schema writes it (<c>date-time</c>).</summary>
    public string? Format { get; init; }

    /// <summary>
    /// For <c>maximum</c>, <c>minimum</c> and the draft-04 boolean forms: true when the bound is exclusive (the instance must be strictly
    /// below or above the limit). The 2019-09 and later <c>exclusiveMaximum</c> and <c>exclusiveMinimum</c> keywords are exclusive by name.
    /// </summary>
    public bool Exclusive { get; init; }

    /// <summary>For <c>deprecated</c> and <c>deprecationMessage</c>: the schema's <c>deprecationMessage</c>, or null when it has none.</summary>
    public string? Message { get; init; }

    /// <summary>
    /// For <c>anyOf</c> and <c>oneOf</c>: the <c>title</c> of each branch, in schema order (the same count as <see cref="Branches"/>), or
    /// null for a branch with no string title. Empty when the keyword did not record them.
    /// </summary>
    public IReadOnlyList<string?> BranchTitles { get; init; } = [];

    /// <summary>
    /// For <c>contains</c>, <c>minContains</c> and <c>maxContains</c>: the number of items that matched the subschema. Null for other keywords.
    /// </summary>
    public long? Count { get; init; }

    /// <summary>
    /// For <c>dependencies</c> and <c>dependentRequired</c>: the property whose presence requires the names in <see cref="Names"/>. Null otherwise.
    /// </summary>
    public string? Trigger { get; init; }
}
