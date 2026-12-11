using System.Globalization;

namespace Csvedit.Core.Formulas;

/// <summary>Parses and displays the invariant numbers used in formulas.</summary>
public static class FormulaNumber
{
    /// <summary>Trims characters accepted by <see cref="char.IsWhiteSpace(char)"/> and parses a finite invariant floating-point number.</summary>
    public static bool TryParse(string text, out double number) => TryParse(text.AsSpan(), out number);

    /// <summary>Parses a number from a span without allocating a string.</summary>
    internal static bool TryParse(ReadOnlySpan<char> text, out double number)
    {
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && double.IsFinite(number))
        {
            return true;
        }

        number = 0;
        return false;
    }

    /// <summary>
    /// Rounds a finite value to 15 significant decimal digits (ties to even) and drops trailing fractional zeros.
    /// Both signs of zero become 0. The original magnitude selects fixed notation for [1e-6, 1e15) and scientific
    /// notation otherwise. Scientific notation uses uppercase E, an explicit exponent sign and at least two exponent digits.
    /// All digits and punctuation use invariant culture.
    /// </summary>
    public static string Format(double number)
    {
        if (!double.IsFinite(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number));
        }

        if (number == 0)
        {
            return "0";
        }

        var invariant = CultureInfo.InvariantCulture;
        double magnitude = Math.Abs(number);
        if (magnitude >= 1e-6 && magnitude < 1e15)
        {
            string rounded = number.ToString("G15", invariant);
            return rounded.Contains('E')
                ? decimal.Parse(rounded, NumberStyles.Float, invariant).ToString("0.####################", invariant)
                : rounded;
        }

        string scientific = number.ToString("E14", invariant);
        int separator = scientific.IndexOf('E');
        string mantissa = scientific[..separator].TrimEnd('0').TrimEnd('.');
        int exponent = int.Parse(scientific.AsSpan(separator + 1), invariant);
        return mantissa + "E" + exponent.ToString("+00;-00", invariant);
    }
}
