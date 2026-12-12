namespace Csvedit.Core.Formulas;

/// <summary>The inferred or explicitly selected type of a CSV column.</summary>
public enum CsvColumnType
{
    Auto,
    Text,
    Integer,
    Decimal,
    Number,
    Boolean,
    Date,
    DateTime,
}
