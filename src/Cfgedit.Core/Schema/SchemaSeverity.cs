namespace Cfgedit.Core.Schema;

/// <summary>
/// How serious a <see cref="SchemaError"/> is. An <see cref="Error"/> makes the instance invalid. A <see cref="Warning"/> is reported and does
/// not: an instance with only warnings is valid (<see cref="EvaluationResult.IsValid"/>). Format checks report warnings unless the
/// <c>format-assertion</c> vocabulary is active, when they are errors.
/// </summary>
public enum SchemaSeverity
{
    /// <summary>A failed check that makes the instance invalid.</summary>
    Error,

    /// <summary>A diagnostic that does not make the instance invalid.</summary>
    Warning,
}
