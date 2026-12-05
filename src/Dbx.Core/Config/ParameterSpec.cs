namespace Dbx.Core.Config;

/// <summary>
/// The type a declared parameter takes, as its <c>type</c> member names it. Text is the default.
/// </summary>
public enum ParameterType
{
    /// <summary>A string, written <c>text</c>. The default when no type is declared.</summary>
    Text,

    /// <summary>A 64-bit signed integer, written <c>int</c>.</summary>
    Int,

    /// <summary>A decimal number, written <c>decimal</c>.</summary>
    Decimal,

    /// <summary>A boolean, written <c>bool</c>.</summary>
    Bool,

    /// <summary>A calendar date, written <c>date</c>; its default is written <c>yyyy-MM-dd</c>.</summary>
    Date,

    /// <summary>A date and time without a zone, written <c>datetime</c>; its default is written <c>yyyy-MM-ddTHH:mm:ss</c>.</summary>
    DateTime,
}

/// <summary>
/// A parameter a saved query declares: its name as the template writes it after <c>@</c>, its type, and its default. The default
/// is a value of the type's CLR type: a string for text, a <see cref="long"/> for int, a <see cref="decimal"/> for decimal, a
/// <see cref="bool"/> for bool, a <see cref="DateOnly"/> for date and a <see cref="DateTime"/> (kind unspecified) for datetime.
/// </summary>
/// <param name="Name">The parameter's name, as written in the template and as the file's parameters member names it.</param>
/// <param name="Type">The declared type. Text when the file declares none.</param>
/// <param name="HasDefault">True when the file gives a default, including a null default.</param>
/// <param name="Default">The default value, or null: when there is none, or when the default is null (which only a nullable parameter may have).</param>
/// <param name="Nullable">True when NULL may be sent for the parameter. False when the file does not say.</param>
public sealed record ParameterSpec(string Name, ParameterType Type, bool HasDefault, object? Default, bool Nullable);
