namespace Csvedit.Core.Formulas;

/// <summary>The evaluation mode selected for the document's file base.</summary>
public enum FormulaMode
{
    /// <summary>Evaluates all formula values in a background job.</summary>
    Full,

    /// <summary>Uses the basic-mode rules for larger files.</summary>
    Basic,
}
