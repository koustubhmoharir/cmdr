using System.Globalization;
using System.Text.RegularExpressions;

namespace Csvedit.Core.Formulas;

internal static class FormulaMath
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    internal static FormulaValue Literal(string text)
    {
        if (long.TryParse(text, NumberStyles.Integer, Invariant, out long integer)) return FormulaValue.FromInteger(integer);
        if (!text.Contains('e', StringComparison.OrdinalIgnoreCase)
            && decimal.TryParse(text, NumberStyles.Float, Invariant, out decimal dec)
            && IsExactDecimal(text, dec))
            return FormulaValue.FromDecimal(dec);
        return FormulaNumber.TryParse(text, out double number) ? FormulaValue.FromNumber(number) : FormulaValue.NumberError;
    }

    private static decimal Dec(FormulaValue value) => value.Kind == FormulaValueKind.Integer ? value.Integer : value.Decimal;
    internal static FormulaValue Binary(FormulaTokenKind op, FormulaValue left, FormulaValue right)
    {
        if (left.Kind == FormulaValueKind.Error) return left;
        if (right.Kind == FormulaValueKind.Error) return right;
        if (!left.IsNumeric || !right.IsNumeric) return FormulaValue.ValueError;
        if (op == FormulaTokenKind.Divide && right.Number == 0) return FormulaValue.DivideByZero;
        if (op == FormulaTokenKind.Power) return FormulaValue.FromNumber(Math.Pow(left.Number, right.Number));
        if (left.Kind != FormulaValueKind.Number && right.Kind != FormulaValueKind.Number)
        {
            try
            {
                decimal a = Dec(left), b = Dec(right);
                decimal result = op switch { FormulaTokenKind.Plus => a + b, FormulaTokenKind.Minus => a - b, FormulaTokenKind.Multiply => a * b, FormulaTokenKind.Divide => a / b, _ => throw new ArgumentException() };
                if (op != FormulaTokenKind.Divide && left.Kind == FormulaValueKind.Integer && right.Kind == FormulaValueKind.Integer && result >= long.MinValue && result <= long.MaxValue) return FormulaValue.FromInteger((long)result);
                return FormulaValue.FromDecimal(result);
            }
            catch (OverflowException) { return FormulaValue.NumberError; }
        }
        return op switch
        {
            FormulaTokenKind.Plus => FormulaValue.FromNumber(left.Number + right.Number),
            FormulaTokenKind.Minus => FormulaValue.FromNumber(left.Number - right.Number),
            FormulaTokenKind.Multiply => FormulaValue.FromNumber(left.Number * right.Number),
            FormulaTokenKind.Divide => FormulaValue.FromNumber(left.Number / right.Number),
            _ => FormulaValue.ValueError,
        };
    }

    internal static FormulaValue Invoke(string name, FormulaValue[] args)
    {
        name = name.ToUpperInvariant();
        foreach (var arg in args) if (arg.Kind == FormulaValueKind.Error) return arg;
        if (name is "PARSEINTEGER" or "PARSEDECIMAL" or "PARSENUMBER" or "PARSELOGICAL" or "VALUE") return Parse(name, args);
        if (name == "PI") return args.Length == 0 ? FormulaValue.FromNumber(Math.PI) : FormulaValue.ValueError;
        if (args.Length == 0 || args.Length > 2 || args.Any(a => !a.IsNumeric)) return FormulaValue.ValueError;
        double x = args[0].Number, y = args.Length == 2 ? args[1].Number : 0;
        try
        {
            switch (name)
            {
                case "ABS" when args.Length == 1:
                    if (args[0].Kind == FormulaValueKind.Integer && args[0].Integer != long.MinValue) return FormulaValue.FromInteger(Math.Abs(args[0].Integer));
                    if (args[0].Kind != FormulaValueKind.Number) return FormulaValue.FromDecimal(Math.Abs(Dec(args[0])));
                    return FormulaValue.FromNumber(Math.Abs(x));
                case "SIGN" when args.Length == 1: return FormulaValue.FromInteger(Math.Sign(x));
                case "INT" when args.Length == 1: return Rounded(args[0], 0, "FLOOR");
                case "TRUNC": case "ROUND": case "ROUNDUP": case "ROUNDDOWN":
                    if (args.Length == 2 && (y != Math.Truncate(y) || y < -28 || y > 28)) return FormulaValue.ValueError;
                    return Rounded(args[0], (int)y, name);
                case "CEILING": case "FLOOR":
                    if (args.Length == 1) y = 1;
                    if (y <= 0) return FormulaValue.ValueError;
                    if (args.All(a => a.Kind != FormulaValueKind.Number))
                        return ExactMultiple(name, args);
                    return FormulaValue.FromNumber((name == "CEILING" ? Math.Ceiling(x / y) : Math.Floor(x / y)) * y);
                case "MOD" when args.Length == 2:
                case "QUOTIENT" when args.Length == 2:
                    if (y == 0) return FormulaValue.DivideByZero;
                    if (args.All(a => a.Kind != FormulaValueKind.Number))
                        return ExactMultiple(name, args);
                    return FormulaValue.FromNumber(name == "MOD"
                        ? x - y * Math.Floor(x / y) : Math.Truncate(x / y));
                case "POWER" when args.Length == 2: return FormulaValue.FromNumber(Math.Pow(x, y));
                case "SQRT" when args.Length == 1: return FormulaValue.FromNumber(Math.Sqrt(x));
                case "EXP" when args.Length == 1: return FormulaValue.FromNumber(Math.Exp(x));
                case "LN" when args.Length == 1: return FormulaValue.FromNumber(Math.Log(x));
                case "LOG" when args.Length is 1 or 2: return FormulaValue.FromNumber(Math.Log(x, args.Length == 1 ? 10 : y));
                case "LOG10" when args.Length == 1: return FormulaValue.FromNumber(Math.Log10(x));
                default: return FormulaValue.ValueError;
            }
        }
        catch (OverflowException) { return FormulaValue.NumberError; }
    }

    private static FormulaValue ExactMultiple(string name, FormulaValue[] args)
    {
        decimal a = Dec(args[0]);
        decimal b = args.Length == 1 ? 1 : Dec(args[1]);
        decimal remainder = a % b;
        decimal result;
        switch (name)
        {
            case "MOD":
                result = remainder != 0 && Math.Sign(remainder) != Math.Sign(b)
                    ? remainder + b : remainder;
                break;
            case "QUOTIENT":
                result = (a - remainder) / b;
                break;
            case "CEILING":
                result = a - remainder;
                if (remainder > 0) result += b;
                break;
            default:
                result = a - remainder;
                if (remainder < 0) result -= b;
                break;
        }
        return args.All(v => v.Kind == FormulaValueKind.Integer)
            && result >= long.MinValue && result <= long.MaxValue
            ? FormulaValue.FromInteger((long)result)
            : FormulaValue.FromDecimal(result);
    }

    private static FormulaValue Rounded(FormulaValue value, int digits, string mode)
    {
        if (value.Kind != FormulaValueKind.Number)
        {
            if (digits >= 0)
            {
                decimal original = Dec(value);
                decimal roundedValue = mode switch
                {
                    "ROUND" => decimal.Round(original, digits, MidpointRounding.AwayFromZero),
                    "FLOOR" => decimal.Floor(original),
                    _ => decimal.Round(original, digits, MidpointRounding.ToZero),
                };
                if (mode == "ROUNDUP" && roundedValue != original)
                {
                    decimal unit = 1;
                    for (int i = 0; i < digits; i++) unit /= 10;
                    roundedValue += Math.Sign(original) * unit;
                }
                return value.Kind == FormulaValueKind.Integer
                    && roundedValue >= long.MinValue && roundedValue <= long.MaxValue
                    ? FormulaValue.FromInteger((long)roundedValue)
                    : FormulaValue.FromDecimal(roundedValue);
            }
            decimal scale = 1;
            for (int i = 0; i < -digits; i++) scale *= 10;
            decimal x = Dec(value), scaled = digits >= 0 ? x * scale : x / scale;
            decimal rounded = mode switch { "ROUND" => Math.Round(scaled, 0, MidpointRounding.AwayFromZero), "ROUNDUP" => Math.Sign(scaled) * Math.Ceiling(Math.Abs(scaled)), "FLOOR" => Math.Floor(scaled), _ => Math.Truncate(scaled) };
            decimal result = digits >= 0 ? rounded / scale : rounded * scale;
            return value.Kind == FormulaValueKind.Integer && result >= long.MinValue && result <= long.MaxValue ? FormulaValue.FromInteger((long)result) : FormulaValue.FromDecimal(result);
        }
        double factor = Math.Pow(10, digits), n = value.Number * factor;
        double r = mode switch { "ROUND" => Math.Round(n, MidpointRounding.AwayFromZero), "ROUNDUP" => Math.Sign(n) * Math.Ceiling(Math.Abs(n)), "FLOOR" => Math.Floor(n), _ => Math.Truncate(n) };
        return FormulaValue.FromNumber(r / factor);
    }

    private static FormulaValue Parse(string name, FormulaValue[] args)
    {
        if (args.Length < 1 || args.Length > (name == "PARSEINTEGER" ? 2 : name is "PARSEDECIMAL" or "PARSENUMBER" ? 3 : 1) || args.Any(a => a.Kind != FormulaValueKind.Text)) return FormulaValue.ValueError;
        string text = args[0].ToText().Trim();
        if (name == "PARSELOGICAL") return bool.TryParse(text, out bool logical) ? FormulaValue.FromBoolean(logical) : FormulaValue.ValueError;
        string decimalSep = ".", groupSep = "";
        if (name == "PARSEINTEGER") { if (args.Length > 1) groupSep = args[1].ToText(); }
        else { if (args.Length > 1) decimalSep = args[1].ToText(); if (args.Length > 2) groupSep = args[2].ToText(); }
        if (decimalSep.Length != 1 || groupSep.Length > 1
            || (name != "PARSEINTEGER" && decimalSep == groupSep)
            || InvalidSeparator(decimalSep[0])
            || (groupSep.Length > 0 && InvalidSeparator(groupSep[0])))
            return FormulaValue.ValueError;
        bool negative = text.StartsWith('(') && text.EndsWith(')');
        if (negative) text = text[1..^1].Trim();
        bool percent = text.EndsWith('%');
        if (percent) text = text[..^1].TrimEnd();
        string d = Regex.Escape(decimalSep), g = Regex.Escape(groupSep);
        string integerPart = groupSep.Length == 0 ? @"\d+" : $@"(?:\d+|\d{{1,3}}(?:{g}\d{{3}})+)";
        string pattern = name == "PARSEINTEGER" && groupSep == decimalSep
            ? $@"^[+-]?{integerPart}(?:[eE][+-]?\d+)?$"
            : $@"^[+-]?(?:{integerPart}(?:{d}\d*)?|{d}\d+)(?:[eE][+-]?\d+)?$";
        if (!Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant) || (negative && (text.StartsWith('+') || text.StartsWith('-')))) return FormulaValue.ValueError;
        if (groupSep.Length > 0) text = text.Replace(groupSep, "");
        text = text.Replace(decimalSep, ".");
        if (negative) text = "-" + text;
        if (name is "PARSENUMBER" or "VALUE")
        {
            if (!FormulaNumber.TryParse(text, out double n)) return FormulaValue.ValueError;
            return FormulaValue.FromNumber(percent ? n / 100 : n);
        }
        if (!decimal.TryParse(text, NumberStyles.Float, Invariant, out decimal value) || !IsExactDecimal(text, value)) return FormulaValue.ValueError;
        if (percent)
        {
            value /= 100;
            if (!IsExactDecimal(text, value, 2)) return FormulaValue.ValueError;
        }
        if (name == "PARSEINTEGER") return value == Math.Truncate(value) && value >= long.MinValue && value <= long.MaxValue ? FormulaValue.FromInteger((long)value) : FormulaValue.ValueError;
        if (name == "VALUE" && !percent && !text.Contains('.') && !text.Contains('e', StringComparison.OrdinalIgnoreCase) && long.TryParse(text, NumberStyles.Integer, Invariant, out long i)) return FormulaValue.FromInteger(i);
        return FormulaValue.FromDecimal(value);
    }
    private static bool InvalidSeparator(char value) =>
        char.IsDigit(value) || char.IsWhiteSpace(value) || value is '+' or '-' or 'e' or 'E' or '%';

    // Compare normalized decimal digits, so even a 32K-digit input uses bounded storage.
    private static bool IsExactDecimal(string text, decimal value, int extraScale = 0)
    {
        ReadOnlySpan<char> input = text.AsSpan().Trim();
        if (!input.IsEmpty && (input[0] == '+' || input[0] == '-')) input = input[1..];
        int exponentAt = input.IndexOfAny('e', 'E');
        ReadOnlySpan<char> mantissa = exponentAt < 0 ? input : input[..exponentAt];
        int exponent = 0;
        if (exponentAt >= 0 && !int.TryParse(input[(exponentAt + 1)..],
                NumberStyles.Integer, Invariant, out exponent)) return false;

        int decimalAt = mantissa.IndexOf('.');
        int fractional = decimalAt < 0 ? 0 : mantissa.Length - decimalAt - 1;
        Span<char> significant = stackalloc char[29];
        int length = 0;
        int trailingZeros = 0;
        bool nonzero = false;
        foreach (char c in mantissa)
        {
            if (c == '.') continue;
            if (!nonzero && c == '0') continue;
            nonzero = true;
            if (c == '0') { trailingZeros++; continue; }
            if ((long)length + trailingZeros >= significant.Length) return false;
            while (trailingZeros > 0) { significant[length++] = '0'; trailingZeros--; }
            significant[length++] = c;
        }
        if (!nonzero) return value == 0;
        if (value == 0) return false;
        long scale = (long)fractional - exponent + extraScale - trailingZeros;
        string actual = Math.Abs(value).ToString("0.############################", Invariant);
        int actualPoint = actual.IndexOf('.');
        int actualFractional = actualPoint < 0 ? 0 : actual.Length - actualPoint - 1;
        ReadOnlySpan<char> actualSpan = actual.AsSpan();
        int start = 0;
        while (start < actualSpan.Length && (actualSpan[start] == '0' || actualSpan[start] == '.')) start++;
        int end = actualSpan.Length;
        while (end > start && actualSpan[end - 1] == '0') end--;
        long actualScale = (long)actualFractional - (actualSpan.Length - end);
        if (scale != actualScale) return false;
        int index = 0;
        for (int i = start; i < end; i++)
        {
            if (actualSpan[i] == '.') continue;
            if (index >= length || actualSpan[i] != significant[index++]) return false;
        }
        return index == length;
    }
}
