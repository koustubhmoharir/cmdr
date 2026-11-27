namespace Cfgedit.Core.Schema;

/// <summary>The outcome of evaluating one instance against a schema.</summary>
public sealed class EvaluationResult
{
    internal EvaluationResult(bool isValid, IReadOnlyList<SchemaError> errors)
    {
        IsValid = isValid;
        Errors = errors;
    }

    /// <summary>
    /// True when there is no <see cref="SchemaSeverity.Error"/>: the instance passes every check that is an error. Warnings do not make it
    /// invalid, so <see cref="Errors"/> may hold warnings when this is true.
    /// </summary>
    public bool IsValid { get; }

    /// <summary>
    /// Every failed check and every warning, in evaluation order, each with its <see cref="SchemaError.Severity"/>. All checks run, except
    /// inside <c>not</c>, whose subschema's errors are not reported (the <c>not</c> itself reports one error). The branches of <c>anyOf</c>
    /// and <c>oneOf</c> are in the error's detail. Use <see cref="SchemaError.Severity"/> to tell the warnings apart.
    /// </summary>
    public IReadOnlyList<SchemaError> Errors { get; }
}
