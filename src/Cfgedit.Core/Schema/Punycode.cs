namespace Cfgedit.Core.Schema;

/// <summary>
/// The RFC 3492 Punycode decoder, bounded: every intermediate value is checked for overflow as RFC 3492 section 6.4 says, and a decoded
/// code point above U+10FFFF is an error. It does not validate IDNA (RFC 5891 and 5892): the code points it decodes are not checked against
/// the IDNA category or context rules. <see cref="IsValidLabel"/> applies the label rules cfgedit checks for an <c>xn--</c> label.
/// </summary>
internal static class Punycode
{
    private const int Base = 36;
    private const int TMin = 1;
    private const int TMax = 26;
    private const int Skew = 38;
    private const int Damp = 700;
    private const int InitialBias = 72;
    private const int InitialN = 0x80;
    private const int MaxCodePoint = 0x10FFFF;

    /// <summary>
    /// Decodes an encoded label (the text after <c>xn--</c>). The part before the last hyphen is basic code points, which must be ASCII; the
    /// rest is the insertion sequence. Returns false when the input is not valid Punycode. An empty input decodes to no code points.
    /// </summary>
    public static bool TryDecode(string encoded, out int[] codePoints)
    {
        codePoints = [];
        var output = new List<int>(encoded.Length);
        int delimiter = encoded.LastIndexOf('-');
        int position = 0;
        if (delimiter >= 0)
        {
            for (int index = 0; index < delimiter; index++)
            {
                if (encoded[index] >= 0x80)
                {
                    return false;
                }

                output.Add(encoded[index]);
            }

            position = delimiter + 1;
        }

        long n = InitialN;
        long i = 0;
        int bias = InitialBias;
        while (position < encoded.Length)
        {
            long oldI = i;
            long weight = 1;
            for (int k = Base; ; k += Base)
            {
                if (position >= encoded.Length)
                {
                    return false;
                }

                int digit = DigitValue(encoded[position++]);
                if (digit < 0)
                {
                    return false;
                }

                // i + digit * weight must stay within int.MaxValue (RFC 3492 section 6.4).
                if (digit > (int.MaxValue - i) / weight)
                {
                    return false;
                }

                i += digit * weight;
                int t = k <= bias ? TMin : k >= bias + TMax ? TMax : k - bias;
                if (digit < t)
                {
                    break;
                }

                if (weight > int.MaxValue / (Base - t))
                {
                    return false;
                }

                weight *= Base - t;
            }

            int length = output.Count + 1;
            bias = Adapt(i - oldI, length, oldI == 0);
            if (i / length > int.MaxValue - n)
            {
                return false;
            }

            n += i / length;
            i %= length;
            if (n > MaxCodePoint)
            {
                return false;
            }

            output.Insert((int)i, (int)n);
            i++;
        }

        codePoints = output.ToArray();
        return true;
    }

    /// <summary>
    /// The label rules for a label that starts with <c>xn--</c> (case-insensitive): the rest must decode, the decoded label must be non-empty,
    /// it must not have a hyphen in both its third and fourth positions (RFC 5891 section 4.2.3.1), and it must not start or end with a
    /// hyphen. A label without the prefix is not an <c>xn--</c> label and is valid here (the ASCII rules are the caller's).
    /// </summary>
    public static bool IsValidLabel(string label)
    {
        if (label.Length < 4 || !string.Equals(label[..4], "xn--", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!TryDecode(label[4..], out int[] decoded) || decoded.Length == 0)
        {
            return false;
        }

        if (decoded.Length >= 4 && decoded[2] == '-' && decoded[3] == '-')
        {
            return false;
        }

        return decoded[0] != '-' && decoded[^1] != '-';
    }

    // RFC 3492 section 5: a basic digit is a letter (either case, value 0 to 25) or a digit (value 26 to 35).
    private static int DigitValue(char character) => character switch
    {
        >= 'a' and <= 'z' => character - 'a',
        >= 'A' and <= 'Z' => character - 'A',
        >= '0' and <= '9' => character - '0' + 26,
        _ => -1,
    };

    // RFC 3492 section 6.1.
    private static int Adapt(long delta, int numPoints, bool firstTime)
    {
        delta = firstTime ? delta / Damp : delta / 2;
        delta += delta / numPoints;
        int k = 0;
        while (delta > ((Base - TMin) * TMax) / 2)
        {
            delta /= Base - TMin;
            k += Base;
        }

        return (int)(k + ((Base - TMin + 1) * delta) / (delta + Skew));
    }
}
