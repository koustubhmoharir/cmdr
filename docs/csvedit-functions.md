# Formula function reference

Function names are case-insensitive. Arguments are separated by commas. Square brackets below mark optional arguments, and `...` means more arguments of the same kind. References use the current view, such as `A1`, `$A$1`, `A1:B10` and `A:A`. See [formulas](csvedit-formulas.md) for reference and operator syntax.

File cells are converted according to their effective column type. A value that does not fit remains Text, and empty text is blank. Formula results retain their actual type and are never reparsed according to their column. Display formatting does not change the value. `TYPE(A1)` reports the actual value kind, `COLUMNTYPE(A1)` reports the column classification, and `RAW(A1)` returns the current unconverted file text. For example, a malformed value in an Integer column can have `TYPE(A1)` equal to `"Text"` while `COLUMNTYPE(A1)` is `"Integer"`.

Arithmetic operators accept numeric text, treat blank as zero and Boolean values as 1 or 0. Numeric functions generally require actual numeric values. Use the parse functions for explicit conversion. Logical functions accept Booleans, numbers, blank and text containing `TRUE` or `FALSE`. Numbers are true when nonzero and blank is false.

A range is accepted only in the reference or range positions described below. Ranges are traversed in row-major order. A reference outside the data reads as blank. A formula's reference to its own column at or below its row also reads as blank.

## Logic and types

| Function | Result |
| --- | --- |
| `IF(test, yes, no)` | Evaluates only the selected branch. |
| `IFS(test, value, ...)` | Evaluates pairs in order and returns the first matching value, or `#N/A` if none match. |
| `IFERROR(value, fallback, ...)` | Returns the first result that is not an error, or the last error if all fail. Arguments are evaluated as needed. |
| `IFNA(value, fallback)` | Uses the fallback only for `#N/A`. |
| `COALESCE(value, ...)` | Returns the first nonblank value, including an error, or `#N/A` if all are blank. |
| `AND(value, ...)`, `OR(value, ...)` | Accept scalars or ranges. A decisive FALSE for AND or TRUE for OR wins over an error encountered earlier. Otherwise the first error is returned. |
| `NOT(value)` | Negates a logical value. |
| `NA()` | Returns `#N/A`. |
| `TYPE(value)` | Returns `Text`, `Integer`, `Decimal`, `Number`, `Boolean`, `Date`, `DateTime` or `Error`. |
| `ISBLANK(value)` | Tests for empty text. Blank is also Text. |
| `ISINTEGER(value)`, `ISDECIMAL(value)`, `ISNUMBER(value)` | Test actual value kinds. ISNUMBER includes Integer, Decimal and Number. |
| `ISTEXT(value)`, `ISLOGICAL(value)`, `ISDATE(value)`, `ISDATETIME(value)` | Test the actual value kind. |
| `ISERROR(value)`, `ISNOTERROR(value)`, `ISNA(value)` | Test errors, including `#N/A`. |

`ISNUMBER("12")` is FALSE, while `ISNUMBER(PARSEINTEGER("12"))` is TRUE. `IFERROR(1/0, NA(), 42)` returns 42. `AND(NA(), FALSE)` returns FALSE.

## Text

Text functions convert their value arguments to text. Positions and lengths use UTF-16 code units and positions start at 1. Text results are limited to 32,767 code units.

| Function | Result |
| --- | --- |
| `LEN(text)` | Length in UTF-16 code units. |
| `LEFT(text[, count])`, `RIGHT(text[, count])` | First or last count units, default 1. |
| `MID(text, start, count)` | Substring beginning at the one-based start. |
| `UPPER(text)`, `LOWER(text)`, `PROPER(text)` | Invariant uppercase, lowercase or title case. |
| `LTRIM(text)`, `RTRIM(text)` | Remove whitespace from the left or right. |
| `TRIM(text[, collapse])` | Remove leading and trailing whitespace. A true collapse argument also replaces each internal whitespace run with one space. |
| `CLEAN(text)` | Remove control characters. |
| `EXACT(a, b)` | Case-sensitive equality. |
| `STARTSWITH(text, prefix)`, `ENDSWITH(text, suffix)`, `CONTAINS(text, part)` | Case-insensitive ordinal tests. |
| `FIND(term, text[, start])`, `SEARCH(term, text[, start])` | One-based position, or `#N/A` when absent. FIND is case-sensitive and SEARCH is case-insensitive. Start defaults to 1. |
| `REPT(text, count)` | Repeat text. |
| `REPLACE(text, start, count, replacement)` | Replace a span at a one-based position. |
| `SUBSTITUTE(text, old, new[, instance])` | Replace case-sensitive occurrences, or only the specified one-based instance. |
| `TEXTBEFORE(text, delimiter[, instance])`, `TEXTAFTER(text, delimiter[, instance])` | Text before or after a case-sensitive delimiter occurrence. Negative instances count from the end. Default is 1. |
| `SPLIT(text, delimiter, index)` | One part using a one-based index. Negative indices count from the end. Missing parts return `#N/A`. |
| `CONCAT(value, ...)` | Join scalars and ranges without a delimiter. |
| `TEXTJOIN(delimiter, ignore_blank, value, ...)` | Join scalars and ranges, optionally skipping blanks. |

For example, `TEXTAFTER("a/b/c", "/", -1)` returns `"c"` and `TEXTJOIN(", ", TRUE, A1:A3)` joins nonblank cells.

## Numbers and conversion

Unless stated otherwise these functions require numeric values. Rounding digits default to zero and must be integers from -28 through 28.

| Function | Result |
| --- | --- |
| `ABS(x)`, `SIGN(x)` | Absolute value or sign. |
| `INT(x)` | Round down toward negative infinity. |
| `ROUND(x[, digits])` | Round to nearest, with ties away from zero. |
| `ROUNDUP(x[, digits])`, `ROUNDDOWN(x[, digits])`, `TRUNC(x[, digits])` | Round away from zero, toward zero or truncate toward zero. |
| `CEILING(x[, multiple])`, `FLOOR(x[, multiple])` | Round toward positive or negative infinity to a positive multiple, default 1. |
| `MOD(x, divisor)`, `QUOTIENT(x, divisor)` | Remainder with the divisor's sign, or quotient truncated toward zero. |
| `POWER(x, exponent)`, `SQRT(x)`, `EXP(x)` | Power, square root or exponential. |
| `LN(x)`, `LOG(x[, base])`, `LOG10(x)` | Natural logarithm or logarithm with base 10 by default. |
| `PI()` | Pi as a Number. |
| `VALUE(text)` | Alias for `PARSENUMBER(text)`. Returns a floating-point Number. |
| `PARSEINTEGER(text[, group_separator])` | Parse an exact integer. Grouping is disabled by default. |
| `PARSEDECIMAL(text[, decimal_separator[, group_separator]])` | Parse an exact Decimal. The default decimal separator is `.` and grouping is disabled. |
| `PARSENUMBER(text[, decimal_separator[, group_separator]])` | Parse a floating-point Number with the same separator defaults. |
| `PARSELOGICAL(text)` | Parse `TRUE` or `FALSE`, ignoring case and surrounding whitespace. |

Numeric parsing accepts properly grouped digits, signs, parentheses for negatives, exponents and a trailing percent sign. An empty group separator disables grouping. Invalid or inexact input returns `#VALUE!`. For example, `PARSEDECIMAL("1.234,5", ",", ".")` returns 1234.5.

## Dates and times

Date and time functions require typed values unless they explicitly parse text. Formats use invariant date and time format strings. Offsets are minutes from UTC or text such as `"Z"` or `"+05:30"`, within ±14 hours.

| Function | Result |
| --- | --- |
| `DATE(year, month, day)` | Construct a Date. |
| `DATETIME(year, month, day[, hour[, minute[, second]]])` | Construct a DateTime without an offset. Omitted time parts are zero. |
| `PARSEDATE(text, format)`, `PARSEDATETIME(text, format)` | Parse using the specified date or date-time format. |
| `TODAY()`, `NOW()`, `UTCNOW()` | Current Date, local DateTime with offset, or UTC DateTime. One clock reading is shared by a calculation. |
| `YEAR(value)`, `MONTH(value)`, `DAY(value)` | Calendar components. |
| `HOUR(value)`, `MINUTE(value)`, `SECOND(value)` | Time components. |
| `WEEKDAY(value)`, `DAYOFYEAR(value)` | Weekday with Monday 1 through Sunday 7, or day of year. |
| `DATEONLY(value)` | Date portion. |
| `EDATE(value, months[, preserve_end])` | Move by whole months. When preserve_end is TRUE, a month-end input stays at month end. |
| `EOMONTH(value[, months])` | Last date of the shifted month, default shift zero. |
| `HASOFFSET(value)`, `OFFSETMINUTES(value)` | Test for or return the offset. OFFSETMINUTES requires an offset. |
| `WITHOFFSET(value, offset)` | Attach or replace an offset without changing the clock time. |
| `CONVERTOFFSET(value, offset)`, `UTC(value)` | Convert an offset-bearing value to another offset or UTC while preserving the instant. |
| `REMOVEOFFSET(value)` | Remove the offset while keeping the clock time. |
| `TEXT(value, format)` | Use an invariant numeric pattern such as `#,##0.00` or `0.0%`, or a date/time pattern such as `yyyy-MM-dd` or `HH:mm:ss`. An explicit offset is required for `zzz`. |

`DATE(2024, 1, 31) + 1` returns February 1. Subtracting two dates or date-times returns days. Both operands must either have offsets or have no offsets.

## Aggregates and references

| Function | Result |
| --- | --- |
| `SUM(value, ...)`, `MIN(value, ...)`, `MAX(value, ...)`, `AVERAGE(value, ...)` | Aggregate scalars or ranges. Blank values are skipped. Non-numeric text in a range is skipped, while a non-numeric scalar gives `#VALUE!`. SUM returns zero and MIN, MAX and AVERAGE return `#N/A` when no numeric values are found. |
| `COUNT(value, ...)` | Count nonblank values convertible to numbers in scalars or ranges. |
| `COUNTA(value, ...)` | Count nonblank values in scalars or ranges, including errors. |
| `COUNTBLANK(reference)` | Count blank cells in a cell or range. |
| `COUNTIF(range, criterion)` | Count matching cells. |
| `SUMIF(range, criterion[, sum_range])` | Sum matching cells or the corresponding cells in a same-sized sum range. Non-numeric and blank values are skipped. |
| `ROW([cell])`, `COLUMN([cell])` | One-based row or view-column position of a cell, or of the current formula when omitted. |
| `ROWS(reference)`, `COLUMNS(reference)` | Height or width of a cell or range. |
| `INDEX(range, row[, column])` | Value at one-based row and column, with column default 1. |
| `MATCH(value, range)` | One-based position of the first exact match in a single row or column, or `#N/A`. |
| `XLOOKUP(value, lookup_range, return_range[, fallback])` | Value at the first exact match in a single row or column. Ranges must have the same dimensions. The fallback is evaluated only when no match exists, otherwise missing matches return `#N/A`. |
| `RAW(cell)` | Current unconverted file text. Only a single file cell is accepted. |
| `COLUMNTYPE(reference)` | Effective classification of a cell or single-column range. Referring to the formula's own column returns `#REF!`. |

Criteria can be values or text beginning with `=`, `<>`, `<`, `<=`, `>` or `>=`. For example, `COUNTIF(A1:A10, ">=10")` counts matches. Comparisons do not generally coerce different types.

Errors normally propagate. `#VALUE!` indicates an invalid argument or conversion, `#DIV/0!` division by zero, `#NUM!` an invalid or overflowing numeric result, `#REF!` an invalid reference and `#N/A` a missing result. Type tests, error handlers and the logical folds have the exceptions described above.
