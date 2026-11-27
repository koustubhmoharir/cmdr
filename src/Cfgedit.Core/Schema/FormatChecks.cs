namespace Cfgedit.Core.Schema;

/// <summary>A check of one format: true when the string has the format.</summary>
internal delegate bool FormatCheck(string value);

/// <summary>
/// The formats cfgedit checks: <c>date-time</c>, <c>date</c>, <c>time</c>, <c>duration</c>, <c>email</c>, <c>hostname</c>, <c>ipv4</c>, <c>ipv6</c>,
/// <c>uri</c>, <c>uri-reference</c>, <c>uuid</c> and <c>regex</c>. Each check is exact to the rule named in its comment; the rules are
/// written out by hand, not with regular expressions, so that a trailing newline or a non-ASCII digit never matches by accident.
/// Other formats are not checked. In particular <c>idn-hostname</c>, <c>idn-email</c>, <c>iri</c> and <c>iri-reference</c> are not: their
/// rules are IDNA and Unicode rules that cfgedit does not carry. A hostname's <c>xn--</c> labels must decode as Punycode (RFC 3492) with the
/// hyphen rules of RFC 5891, but their code points are not checked against the IDNA 2008 categories and context rules.
/// </summary>
internal static partial class FormatChecks
{
    private static readonly Dictionary<string, FormatCheck> Checks = new(StringComparer.Ordinal)
    {
        ["date-time"] = IsDateTime,
        ["date"] = IsDate,
        ["time"] = IsTime,
        ["duration"] = IsDuration,
        ["email"] = IsEmail,
        ["hostname"] = IsHostname,
        ["ipv4"] = IsIpv4,
        ["ipv6"] = IsIpv6,
        ["uri"] = IsUri,
        ["uri-reference"] = IsUriReference,
        ["uuid"] = IsUuid,
        ["regex"] = IsRegex,
    };

    /// <summary>The check of a format name, or false when cfgedit does not check that format.</summary>
    public static bool TryGet(string format, out FormatCheck? check) => Checks.TryGetValue(format, out check);

    // RFC 4122 section 3: 8-4-4-4-12 hexadecimal digits, in either case.
    private static bool IsUuid(string value)
    {
        if (value.Length != 36)
        {
            return false;
        }

        for (int index = 0; index < value.Length; index++)
        {
            bool hyphen = index is 8 or 13 or 18 or 23;
            if (hyphen ? value[index] != '-' : !IsHexDigit(value[index]))
            {
                return false;
            }
        }

        return true;
    }

    // RFC 2673 section 3.2: four decimal octets, each 0 to 255 without a leading zero (dec-octet), separated by single dots.
    private static bool IsIpv4(string value)
    {
        string[] parts = value.Split('.');
        return parts.Length == 4 && parts.All(IsDecimalOctet);
    }

    private static bool IsDecimalOctet(string part)
    {
        if (part.Length is 0 or > 3 || !part.All(IsAsciiDigit))
        {
            return false;
        }

        if (part.Length > 1 && part[0] == '0')
        {
            return false;
        }

        return int.Parse(part, System.Globalization.CultureInfo.InvariantCulture) <= 255;
    }

    // RFC 4291 section 2.2: the text forms. Groups are one to four hex digits. "::" stands for one or more groups of zeros, at most once.
    // The last 32 bits may be written as a dotted IPv4 address (RFC 4291 section 2.2 form 3), which counts as two groups.
    private static bool IsIpv6(string value)
    {
        int compressed = value.IndexOf("::", StringComparison.Ordinal);
        if (compressed >= 0 && value.IndexOf("::", compressed + 1, StringComparison.Ordinal) >= 0)
        {
            return false;
        }

        string head = compressed >= 0 ? value[..compressed] : value;
        string tail = compressed >= 0 ? value[(compressed + 2)..] : "";
        List<string>? headGroups = SplitGroups(head);
        List<string>? tailGroups = SplitGroups(tail);
        if (headGroups is null || tailGroups is null)
        {
            return false;
        }

        // A dotted IPv4 address may only be the last group of the whole address, so it cannot stand before "::".
        if (compressed >= 0 && headGroups.Any(group => group.Contains('.')))
        {
            return false;
        }

        var all = headGroups.Concat(tailGroups).ToList();
        int count = 0;
        for (int index = 0; index < all.Count; index++)
        {
            string group = all[index];
            if (group.Contains('.'))
            {
                if (index != all.Count - 1 || !IsIpv4(group))
                {
                    return false;
                }

                count += 2;
            }
            else if (IsHexGroup(group))
            {
                count++;
            }
            else
            {
                return false;
            }
        }

        // "::" stands for one or more groups of zeros, so with it there are at most seven explicit groups.
        return compressed >= 0 ? count <= 7 : count == 8;
    }

    // The groups of one side of "::", or null when a group is empty. An empty side has no groups.
    private static List<string>? SplitGroups(string side)
    {
        if (side.Length == 0)
        {
            return [];
        }

        string[] groups = side.Split(':');
        return groups.Any(group => group.Length == 0) ? null : groups.ToList();
    }

    private static bool IsHexGroup(string group) => group.Length is >= 1 and <= 4 && group.All(IsHexDigit);

    // RFC 1123 section 2.1 with RFC 1034 section 3.5: labels of 1 to 63 letters, digits and hyphens, no hyphen at either end of a label, and at
    // most 253 characters (255 octets with the length bytes). A label may start with a digit. A trailing dot is not allowed.
    private static bool IsHostname(string value)
    {
        if (value.Length is 0 or > 253)
        {
            return false;
        }

        foreach (string label in value.Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
            {
                return false;
            }

            if (!label.All(character => IsAsciiLetter(character) || IsAsciiDigit(character) || character == '-'))
            {
                return false;
            }

            // An xn-- label must decode as Punycode with the hyphen rules (Punycode.IsValidLabel).
            if (!Punycode.IsValidLabel(label))
            {
                return false;
            }
        }

        return true;
    }

    // Any string that the regex translator accepts as ECMA-262 syntax. A pattern that is valid but cannot be translated counts as valid.
    private static bool IsRegex(string value) => EcmaRegex.IsValidSyntax(value);

    private static bool IsAsciiDigit(char character) => character is >= '0' and <= '9';

    private static bool IsAsciiLetter(char character) => character is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsHexDigit(char character) => IsAsciiDigit(character) || character is (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    // Reads exactly <paramref name="count"/> ASCII digits at <paramref name="index"/>, advancing it. False when there are fewer or one is not a digit.
    private static bool ReadDigits(string value, ref int index, int count, out int number)
    {
        number = 0;
        if (index + count > value.Length)
        {
            return false;
        }

        for (int offset = 0; offset < count; offset++)
        {
            char character = value[index + offset];
            if (!IsAsciiDigit(character))
            {
                return false;
            }

            number = number * 10 + (character - '0');
        }

        index += count;
        return true;
    }
}
