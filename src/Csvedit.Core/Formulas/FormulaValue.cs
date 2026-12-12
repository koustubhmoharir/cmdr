using System.Globalization;
using System.Runtime.InteropServices;

namespace Csvedit.Core.Formulas;

/// <summary>The kind of value held in a formula cell.</summary>
public enum FormulaValueKind
{
    /// <summary>Text, including empty text.</summary>
    Text,
    /// <summary>A signed 64-bit integer.</summary>
    Integer,
    /// <summary>An exact decimal.</summary>
    Decimal,
    /// <summary>A finite floating-point number.</summary>
    Number,
    /// <summary>A logical value.</summary>
    Boolean,
    /// <summary>A calendar date.</summary>
    Date,
    /// <summary>A local clock value with an optional offset.</summary>
    DateTime,
    /// <summary>A formula error.</summary>
    Error,
}

/// <summary>A formula result or a cell read by a formula.</summary>
public readonly record struct FormulaValue
{
    /// <summary>Maximum text length in UTF-16 code units.</summary>
    public const int MaxTextLength = 32_767;
    /// <summary>Empty text.</summary>
    public static FormulaValue Blank => default;
    /// <summary>An invalid value.</summary>
    public static FormulaValue ValueError { get; } = new(FormulaValueKind.Error, content: "#VALUE!");
    /// <summary>A zero divisor.</summary>
    public static FormulaValue DivideByZero { get; } = new(FormulaValueKind.Error, content: "#DIV/0!");
    /// <summary>A broken reference.</summary>
    public static FormulaValue ReferenceError { get; } = new(FormulaValueKind.Error, content: "#REF!");
    /// <summary>An invalid numeric result.</summary>
    public static FormulaValue NumberError { get; } = new(FormulaValueKind.Error, content: "#NUM!");
    /// <summary>A missing value error.</summary>
    public static FormulaValue NotAvailable { get; } = new(FormulaValueKind.Error, content: "#N/A");
    internal static FormulaValue Unavailable { get; } = new(FormulaValueKind.Error, content: "…");
    /// <summary>The value kind.</summary>
    public FormulaValueKind Kind { get; }
    [StructLayout(LayoutKind.Explicit)]
    private struct Payload
    {
        [FieldOffset(0)] public long Integer;
        [FieldOffset(0)] public decimal Decimal;
        [FieldOffset(0)] public double Number;
        [FieldOffset(0)] public long Ticks;
        [FieldOffset(8)] public long OffsetTicks;
    }
    private readonly Payload _payload;
    private readonly string? _content;
    /// <summary>Whether this is empty text.</summary>
    public bool IsEmpty => Kind == FormulaValueKind.Text && string.IsNullOrEmpty(_content);
    /// <summary>Whether this is a numeric value.</summary>
    public bool IsNumeric => Kind is FormulaValueKind.Integer or FormulaValueKind.Decimal or FormulaValueKind.Number;
    /// <summary>The numeric value as a double.</summary>
    public double Number => Kind switch { FormulaValueKind.Integer => _payload.Integer, FormulaValueKind.Decimal => (double)_payload.Decimal, FormulaValueKind.Number => _payload.Number, _ => 0 };
    /// <summary>The integer payload.</summary>
    public long Integer => _payload.Integer;
    /// <summary>The decimal payload.</summary>
    public decimal Decimal => _payload.Decimal;
    /// <summary>The logical payload.</summary>
    public bool Boolean => Kind == FormulaValueKind.Boolean && _payload.Integer != 0;
    /// <summary>The date or local clock payload.</summary>
    public DateTime Temporal => Kind is FormulaValueKind.Date or FormulaValueKind.DateTime ? new(_payload.Ticks) : default;
    /// <summary>The optional time zone offset.</summary>
    public TimeSpan? Offset => Kind != FormulaValueKind.DateTime || _payload.OffsetTicks == long.MinValue ? null : TimeSpan.FromTicks(_payload.OffsetTicks);
    private FormulaValue(FormulaValueKind kind, long integer = 0, decimal dec = 0, double number = 0, DateTime temporal = default, TimeSpan? offset = null, string? content = null)
    {
        Kind = kind;
        _content = content;
        _payload = default;
        switch (kind)
        {
            case FormulaValueKind.Integer: case FormulaValueKind.Boolean: _payload.Integer = integer; break;
            case FormulaValueKind.Decimal: _payload.Decimal = dec; break;
            case FormulaValueKind.Number: _payload.Number = number; break;
            case FormulaValueKind.Date: case FormulaValueKind.DateTime:
                _payload.Ticks = temporal.Ticks;
                _payload.OffsetTicks = offset?.Ticks ?? long.MinValue;
                break;
        }
    }
    /// <summary>Creates an integer.</summary>
    public static FormulaValue FromInteger(long value) => new(FormulaValueKind.Integer, integer: value);
    /// <summary>Creates a decimal.</summary>
    public static FormulaValue FromDecimal(decimal value) => new(FormulaValueKind.Decimal, dec: value);
    /// <summary>Creates a finite number or a numeric error.</summary>
    public static FormulaValue FromNumber(double value) => double.IsFinite(value) ? new(FormulaValueKind.Number, number: value) : NumberError;
    /// <summary>Creates a logical value.</summary>
    public static FormulaValue FromBoolean(bool value) => new(FormulaValueKind.Boolean, integer: value ? 1 : 0);
    /// <summary>Creates a calendar date.</summary>
    public static FormulaValue FromDate(DateTime value) => new(FormulaValueKind.Date, temporal: DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified));
    /// <summary>Creates a local date and time with an optional offset.</summary>
    public static FormulaValue FromDateTime(DateTime value, TimeSpan? offset = null) => new(FormulaValueKind.DateTime, temporal: DateTime.SpecifyKind(value, DateTimeKind.Unspecified), offset: offset);
    /// <summary>Creates text subject to the length limit.</summary>
    public static FormulaValue FromText(string text) => text.Length == 0 ? default : text.Length <= MaxTextLength ? new(FormulaValueKind.Text, content: text) : ValueError;
    /// <summary>Coerces text to a number.</summary>
    public FormulaValue ToNumber() => Kind switch
    {
        FormulaValueKind.Text when IsEmpty => FromInteger(0),
        FormulaValueKind.Text => FormulaNumber.TryParse(_content!, out double number) ? FromNumber(number) : ValueError,
        FormulaValueKind.Error => this,
        _ when IsNumeric => this,
        _ => ValueError,
    };
    // Compare only the active payload. Inspecting the other fields of the union can
    // interpret arbitrary bits as an invalid decimal or date.
    public bool Equals(FormulaValue other) => Kind == other.Kind && Kind switch
    {
        FormulaValueKind.Decimal => Decimal == other.Decimal,
        FormulaValueKind.Number => Number.Equals(other.Number),
        FormulaValueKind.Integer or FormulaValueKind.Boolean => _payload.Integer == other._payload.Integer,
        FormulaValueKind.Date or FormulaValueKind.DateTime => Temporal == other.Temporal && Offset == other.Offset,
        _ => _content == other._content,
    };

    public override int GetHashCode() => Kind switch
    {
        FormulaValueKind.Decimal => HashCode.Combine(Kind, Decimal),
        FormulaValueKind.Number => HashCode.Combine(Kind, Number),
        FormulaValueKind.Integer or FormulaValueKind.Boolean => HashCode.Combine(Kind, _payload.Integer),
        FormulaValueKind.Date or FormulaValueKind.DateTime => HashCode.Combine(Kind, Temporal, Offset),
        _ => HashCode.Combine(Kind, _content),
    };

    public override string ToString() => $"{Kind} {ToText()}";

    /// <summary>Formats the value using invariant conventions.</summary>
    public string ToText() => Kind switch
    {
        FormulaValueKind.Integer => _payload.Integer.ToString(CultureInfo.InvariantCulture),
        FormulaValueKind.Decimal => _payload.Decimal.ToString("0.############################", CultureInfo.InvariantCulture),
        FormulaValueKind.Number => FormulaNumber.Format(_payload.Number),
        FormulaValueKind.Boolean => Boolean ? "TRUE" : "FALSE",
        FormulaValueKind.Date => Temporal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        FormulaValueKind.DateTime => Temporal.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + FormatOffset(Offset),
        _ => _content ?? string.Empty,
    };
    private static string FormatOffset(TimeSpan? offset) => offset is null ? "" : offset.Value == TimeSpan.Zero ? "Z" : (offset.Value < TimeSpan.Zero ? "-" : "+") + offset.Value.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);
}
