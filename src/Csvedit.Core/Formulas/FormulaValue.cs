namespace Csvedit.Core.Formulas;

/// <summary>The kind of value held in a formula cell.</summary>
public enum FormulaValueKind
{
    /// <summary>An empty or missing cell.</summary>
    Blank,
    /// <summary>A finite double.</summary>
    Number,
    /// <summary>A string, including an empty string.</summary>
    Text,
    /// <summary>An error that propagates through the expression.</summary>
    Error,
}

/// <summary>A formula result or a cell read by a formula.</summary>
public readonly record struct FormulaValue
{
    /// <summary>The maximum length of a text result, in UTF-16 code units.</summary>
    public const int MaxTextLength = 32_767;

    /// <summary>An empty or missing cell.</summary>
    public static FormulaValue Blank => default;

    /// <summary>An invalid value or an oversized text result.</summary>
    public static FormulaValue ValueError { get; } = new(FormulaValueKind.Error, 0, "#VALUE!");

    /// <summary>A zero divisor.</summary>
    public static FormulaValue DivideByZero { get; } = new(FormulaValueKind.Error, 0, "#DIV/0!");

    /// <summary>A broken reference.</summary>
    public static FormulaValue ReferenceError { get; } = new(FormulaValueKind.Error, 0, "#REF!");

    /// <summary>A non-finite numeric result.</summary>
    public static FormulaValue NumberError { get; } = new(FormulaValueKind.Error, 0, "#NUM!");

    /// <summary>A read of a formula value that has yet to be calculated.</summary>
    internal static FormulaValue Unavailable { get; } = new(FormulaValueKind.Error, 0, "…");

    /// <summary>The value's kind.</summary>
    public FormulaValueKind Kind { get; }

    /// <summary>The numeric payload, or zero for all other kinds.</summary>
    public double Number { get; }

    /// <summary>The string or error payload, or null when the value has neither.</summary>
    private string? Content { get; }

    /// <summary>Creates a value with the given kind and payload.</summary>
    private FormulaValue(FormulaValueKind kind, double number, string? content)
    {
        Kind = kind;
        Number = number;
        Content = content;
    }

    /// <summary>Creates a finite number, or returns #NUM! for a non-finite result.</summary>
    public static FormulaValue FromNumber(double number) => double.IsFinite(number)
        ? new(FormulaValueKind.Number, number, null)
        : NumberError;

    /// <summary>Creates a text value, or returns #VALUE! when the text exceeds the length limit.</summary>
    public static FormulaValue FromText(string text) => text.Length <= MaxTextLength
        ? new(FormulaValueKind.Text, 0, text)
        : ValueError;

    /// <summary>Coerces blank to zero and parses text as a number. Returns the existing or coercion error on failure.</summary>
    public FormulaValue ToNumber() => Kind switch
    {
        FormulaValueKind.Blank => FromNumber(0),
        FormulaValueKind.Text => FormulaNumber.TryParse(Content!, out double number) ? FromNumber(number) : ValueError,
        _ => this,
    };

    /// <summary>Formats a number, returns the text or error spelling, or returns an empty string for blank.</summary>
    public string ToText() => Kind == FormulaValueKind.Number ? FormulaNumber.Format(Number) : Content ?? string.Empty;
}
