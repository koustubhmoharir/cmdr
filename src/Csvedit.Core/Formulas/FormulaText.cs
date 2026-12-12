using System.Globalization;
using System.Text;

namespace Csvedit.Core.Formulas;

internal static class FormulaText
{
    internal static FormulaValue Invoke(string name, FormulaValue[] args)
    {
        foreach (var arg in args)
            if (arg.Kind == FormulaValueKind.Error) return arg;
        string text = args[0].ToText();
        FormulaValue T(string value) => FormulaValue.FromText(value);
        FormulaValue B(bool value) => FormulaValue.FromBoolean(value);
        bool Number(int index, double fallback, out double value)
        {
            if (index >= args.Length) { value = fallback; return true; }
            var n = args[index].ToNumber();
            value = Math.Truncate(n.Number);
            return n.Kind != FormulaValueKind.Error;
        }
        switch (name)
        {
            case "LEN": return FormulaValue.FromInteger(text.Length);
            case "UPPER": return T(text.ToUpperInvariant());
            case "LOWER": return T(text.ToLowerInvariant());
            case "PROPER": return T(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()));
            case "LTRIM": return T(text.TrimStart());
            case "RTRIM": return T(text.TrimEnd());
            case "TRIM":
                var collapse = args.Length == 1 ? FormulaValue.FromBoolean(false) : FormulaEvaluator.Logical(args[1]);
                if (collapse.Kind == FormulaValueKind.Error) return collapse;
                text = text.Trim();
                if (!collapse.Boolean) return T(text);
                var clean = new StringBuilder(text.Length);
                bool space = false;
                foreach (char c in text)
                {
                    if (char.IsWhiteSpace(c)) { if (!space) clean.Append(' '); space = true; }
                    else { clean.Append(c); space = false; }
                }
                return T(clean.ToString());
            case "CLEAN":
                var cleaned = new StringBuilder(text.Length);
                foreach (char c in text) if (!char.IsControl(c)) cleaned.Append(c);
                return T(cleaned.ToString());
            case "EXACT": return B(string.Equals(text, args[1].ToText(), StringComparison.Ordinal));
            case "STARTSWITH": return B(text.StartsWith(args[1].ToText(), StringComparison.OrdinalIgnoreCase));
            case "ENDSWITH": return B(text.EndsWith(args[1].ToText(), StringComparison.OrdinalIgnoreCase));
            case "CONTAINS": return B(text.Contains(args[1].ToText(), StringComparison.OrdinalIgnoreCase));
            case "LEFT": case "RIGHT": case "MID":
                if (!Number(1, 1, out double pos) || pos < (name == "MID" ? 1 : 0)) return FormulaValue.ValueError;
                double count = pos;
                if (name == "MID" && (!Number(2, 0, out count) || count < 0)) return FormulaValue.ValueError;
                int start = name switch { "LEFT" => 0, "RIGHT" => (int)Math.Max(0, text.Length - pos), _ => (int)Math.Min(text.Length, pos - 1) };
                int end = name == "RIGHT" ? text.Length : (int)Math.Min(text.Length, start + count);
                if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1])) start++;
                if (end > 0 && end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end])) end--;
                return T(end <= start ? "" : text[start..end]);
            case "FIND": case "SEARCH":
                if (!Number(2, 1, out double findStart) || findStart < 1) return FormulaValue.ValueError;
                // The first argument is the search term, the second is the searched text.
                string haystack = args[1].ToText();
                if (findStart > haystack.Length + 1.0) return FormulaValue.ValueError;
                int found = haystack.IndexOf(text, (int)findStart - 1, name == "FIND" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
                return found < 0 ? FormulaValue.NotAvailable : FormulaValue.FromInteger(found + 1);
            case "REPT":
                if (!Number(1, 0, out double repetitions) || repetitions < 0 || (text.Length != 0 && repetitions > FormulaValue.MaxTextLength / text.Length)) return FormulaValue.ValueError;
                if (text.Length == 0 || repetitions == 0) return T("");
                return T(string.Concat(Enumerable.Repeat(text, (int)repetitions)));
            case "REPLACE":
                if (!Number(1, 0, out double replaceStart) || replaceStart < 1 || !Number(2, 0, out double replaceCount) || replaceCount < 0) return FormulaValue.ValueError;
                int from = (int)Math.Min(text.Length, replaceStart - 1);
                int to = (int)Math.Min(text.Length, from + replaceCount);
                string replacement = args[3].ToText();
                if ((long)from + replacement.Length + text.Length - to > FormulaValue.MaxTextLength) return FormulaValue.ValueError;
                return T(string.Concat(text.AsSpan(0, from), replacement, text.AsSpan(to)));
            case "SUBSTITUTE":
                string old = args[1].ToText(), substitute = args[2].ToText();
                if (old.Length == 0 || !Number(3, 0, out double instance) || (args.Length > 3 && instance <= 0)) return FormulaValue.ValueError;
                var sb = new StringBuilder();
                int cursor = 0, occurrence = 0, at;
                while ((at = text.IndexOf(old, cursor, StringComparison.Ordinal)) >= 0)
                {
                    occurrence++;
                    bool replace = args.Length == 3 || occurrence == instance;
                    string part = replace ? substitute : old;
                    if ((long)sb.Length + at - cursor + part.Length > FormulaValue.MaxTextLength) return FormulaValue.ValueError;
                    sb.Append(text, cursor, at - cursor).Append(part);
                    cursor = at + old.Length;
                }
                if ((long)sb.Length + text.Length - cursor > FormulaValue.MaxTextLength) return FormulaValue.ValueError;
                return T(sb.Append(text, cursor, text.Length - cursor).ToString());
            case "TEXTBEFORE": case "TEXTAFTER": case "SPLIT":
                string delimiter = args[1].ToText();
                if (delimiter.Length == 0 || !Number(2, 1, out double index) || index == 0) return FormulaValue.ValueError;
                var positions = new List<int>();
                int next = 0, match;
                while ((match = text.IndexOf(delimiter, next, StringComparison.Ordinal)) >= 0) { positions.Add(match); next = match + delimiter.Length; }
                if (name == "SPLIT")
                {
                    double partIndex = index > 0 ? index - 1 : positions.Count + 1.0 + index;
                    if (partIndex < 0 || partIndex > positions.Count) return FormulaValue.NotAvailable;
                    int part = (int)partIndex;
                    int begin = part == 0 ? 0 : positions[part - 1] + delimiter.Length;
                    int finish = part == positions.Count ? text.Length : positions[part];
                    return T(text[begin..finish]);
                }
                double occurrenceIndex = index > 0 ? index - 1 : positions.Count + index;
                if (occurrenceIndex < 0 || occurrenceIndex >= positions.Count) return FormulaValue.NotAvailable;
                int location = positions[(int)occurrenceIndex];
                return T(name == "TEXTBEFORE" ? text[..location] : text[(location + delimiter.Length)..]);
            default: return FormulaValue.ValueError;
        }
    }
}
