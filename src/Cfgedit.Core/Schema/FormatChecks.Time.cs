namespace Cfgedit.Core.Schema;

// The date and time formats: RFC 3339 section 5.6 (date-time, date, time) and its Appendix A (duration).
internal static partial class FormatChecks
{
    // RFC 3339 section 5.6: date-fullyear "-" date-month "-" date-mday. Four year digits, month 01 to 12, and a day that the month has.
    private static bool IsDate(string value)
    {
        int index = 0;
        return ReadFullDate(value, ref index) && index == value.Length;
    }

    // RFC 3339 section 5.6: full-time, which has an offset. The suite and RFC 3339 agree that a time without an offset is not a time.
    private static bool IsTime(string value)
    {
        int index = 0;
        return ReadTime(value, ref index) && index == value.Length;
    }

    // RFC 3339 section 5.6: full-date, then "T" or "t" (RFC 3339 allows lower case), then full-time.
    private static bool IsDateTime(string value)
    {
        int index = 0;
        if (!ReadFullDate(value, ref index) || index >= value.Length || value[index] is not ('T' or 't'))
        {
            return false;
        }

        index++;
        return ReadTime(value, ref index) && index == value.Length;
    }

    // RFC 3339 Appendix A, with the suite's reading: "P", then either a week count alone, or a date part (years, months, days, each
    // optional, in that order, and a month may follow a year directly but a day may not follow a year), then an optional "T" with a
    // time part (hours, minutes, seconds, with the same order rules). A fraction of a second is not part of the duration grammar.
    private static bool IsDuration(string value)
    {
        int length = value.Length;
        if (length < 2 || value[0] != 'P')
        {
            return false;
        }

        int index = 1;
        if (index < length && value[index] != 'T')
        {
            int start = index;
            if (TryReadComponent(value, ref index, out char week) && week == 'W')
            {
                return index == length;
            }

            index = start;

            // Years may be followed by a month only, and a month by a day only. The states are the designator just read.
            int dateState = 0;
            while (index < length && value[index] != 'T')
            {
                if (!TryReadComponent(value, ref index, out char designator))
                {
                    return false;
                }

                dateState = (designator, dateState) switch
                {
                    ('Y', 0) => 1,
                    ('M', 0 or 1) => 2,
                    ('D', 0 or 2) => 3,
                    _ => -1,
                };
                if (dateState < 0)
                {
                    return false;
                }
            }

            if (index == length)
            {
                return true;
            }
        }

        if (index >= length || value[index] != 'T')
        {
            return false;
        }

        index++;
        if (index == length)
        {
            return false;
        }

        // Hours may be followed by minutes only, and minutes by seconds only.
        int timeState = 0;
        while (index < length)
        {
            if (!TryReadComponent(value, ref index, out char designator))
            {
                return false;
            }

            timeState = (designator, timeState) switch
            {
                ('H', 0) => 1,
                ('M', 0 or 1) => 2,
                ('S', 0 or 2) => 3,
                _ => -1,
            };
            if (timeState < 0)
            {
                return false;
            }
        }

        return true;
    }

    // One duration component: one or more ASCII digits and a designator letter (Y, M, W, D, H or S).
    private static bool TryReadComponent(string value, ref int index, out char designator)
    {
        designator = '\0';
        int start = index;
        while (index < value.Length && IsAsciiDigit(value[index]))
        {
            index++;
        }

        if (index == start || index >= value.Length || value[index] is not ('Y' or 'M' or 'W' or 'D' or 'H' or 'S'))
        {
            return false;
        }

        designator = value[index];
        index++;
        return true;
    }

    // full-date at the index, advancing it. False when the date is malformed or does not exist (February 29 of a common year).
    private static bool ReadFullDate(string value, ref int index)
    {
        if (!ReadDigits(value, ref index, 4, out int year) || !Expect(value, ref index, '-')
            || !ReadDigits(value, ref index, 2, out int month) || month is < 1 or > 12
            || !Expect(value, ref index, '-'))
        {
            return false;
        }

        return ReadDigits(value, ref index, 2, out int day) && day >= 1 && day <= DaysInMonth(year, month);
    }

    private static int DaysInMonth(int year, int month) => month switch
    {
        2 => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    // full-time at the index (partial-time then time-offset), advancing it. A second of 60 is a leap second, which RFC 3339 allows only at the
    // end of a UTC day: the time, less its offset, must be 23:59 UTC.
    private static bool ReadTime(string value, ref int index)
    {
        if (!ReadDigits(value, ref index, 2, out int hour) || hour > 23 || !Expect(value, ref index, ':')
            || !ReadDigits(value, ref index, 2, out int minute) || minute > 59 || !Expect(value, ref index, ':')
            || !ReadDigits(value, ref index, 2, out int second) || second > 60)
        {
            return false;
        }

        if (index < value.Length && value[index] == '.')
        {
            index++;
            int digits = 0;
            while (index < value.Length && IsAsciiDigit(value[index]))
            {
                index++;
                digits++;
            }

            if (digits == 0)
            {
                return false;
            }
        }

        int offset;
        if (index < value.Length && value[index] is 'Z' or 'z')
        {
            index++;
            offset = 0;
        }
        else if (index < value.Length && value[index] is '+' or '-')
        {
            int sign = value[index] == '-' ? -1 : 1;
            index++;
            if (!ReadDigits(value, ref index, 2, out int offsetHours) || offsetHours > 23 || !Expect(value, ref index, ':')
                || !ReadDigits(value, ref index, 2, out int offsetMinutes) || offsetMinutes > 59)
            {
                return false;
            }

            offset = sign * (offsetHours * 60 + offsetMinutes);
        }
        else
        {
            return false;
        }

        if (second < 60)
        {
            return true;
        }

        int utc = ((hour * 60 + minute - offset) % 1440 + 1440) % 1440;
        return utc == 23 * 60 + 59;
    }

    // Consumes the character when it is the expected one.
    private static bool Expect(string value, ref int index, char expected)
    {
        if (index < value.Length && value[index] == expected)
        {
            index++;
            return true;
        }

        return false;
    }
}
