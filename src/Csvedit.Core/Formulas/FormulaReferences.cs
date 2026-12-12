using System.Text;

namespace Csvedit.Core.Formulas;

/// <summary>Finds and changes A1 references in formula drafts.</summary>
public static class FormulaReferences
{
    private readonly record struct Reference(int Start, int Length, int Column, int Row, bool FixedColumn, bool FixedRow);

    /// <summary>Finds a cell reference at either boundary or inside the reference.</summary>
    public static (int Start, int Length, int Column, int Row, bool FixedColumn, bool FixedRow)? At(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);
        foreach (var reference in Find(text))
            if (reference.Row != 0 && caret >= reference.Start && caret <= reference.Start + reference.Length)
                return (reference.Start, reference.Length, reference.Column, reference.Row, reference.FixedColumn, reference.FixedRow);
        return null;
    }

    /// <summary>Cycles the reference at the caret or references intersecting the selection.</summary>
    public static (string Text, int Anchor, int Caret) Cycle(string text, int anchor, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(anchor);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(anchor, text.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, text.Length);
        int low = Math.Min(anchor, caret), high = Math.Max(anchor, caret);
        var references = Find(text).Where(r => low == high
            ? low >= r.Start && low <= r.Start + r.Length
            : low < r.Start + r.Length && high > r.Start).ToList();
        if (low == high && references.Count > 1) references.RemoveRange(1, references.Count - 1);
        if (references.Count == 0) return (text, anchor, caret);

        var result = new StringBuilder();
        int pos = 0, newAnchor = anchor, newCaret = caret, delta = 0;
        foreach (var r in references)
        {
            string old = text.Substring(r.Start, r.Length);
            bool fixedColumn = !r.FixedColumn;
            bool fixedRow = r.Row != 0 && r.FixedColumn == r.FixedRow;
            string bare = old.Replace("$", "");
            int digits = 0;
            while (digits < bare.Length && char.IsAsciiLetter(bare[digits])) digits++;
            string replacement = (fixedColumn ? "$" : "") + bare[..digits] + (fixedRow ? "$" : "") + bare[digits..];
            result.Append(text, pos, r.Start - pos).Append(replacement);
            newAnchor = Map(anchor, newAnchor, r, old, replacement, delta);
            newCaret = Map(caret, newCaret, r, old, replacement, delta);
            delta += replacement.Length - r.Length;
            pos = r.Start + r.Length;
        }
        result.Append(text, pos, text.Length - pos);
        return (result.ToString(), newAnchor, newCaret);
    }

    private static int Map(int original, int current, Reference r, string old, string replacement, int delta)
    {
        if (original < r.Start) return current;
        if (original >= r.Start + r.Length) return current + replacement.Length - old.Length;
        if (original == r.Start) return r.Start + delta;
        int characters = 0;
        for (int i = 0; i < original - r.Start; i++)
            if (old[i] != '$') characters++;
        int index = 0;
        while (index < replacement.Length && characters > 0)
            if (replacement[index++] != '$') characters--;
        return r.Start + delta + index;
    }

    private static List<Reference> Find(string text)
    {
        var lexer = new FormulaLexer(text);
        var tokens = new List<FormulaToken>();
        FormulaToken token;
        while ((token = lexer.Next()).Kind != FormulaTokenKind.End) tokens.Add(token);
        var result = new List<Reference>();
        for (int i = 0; i < tokens.Count; i++)
        {
            token = tokens[i];
            if (token.Kind != FormulaTokenKind.Word || i + 1 < tokens.Count && tokens[i + 1].Kind == FormulaTokenKind.Open) continue;
            if (!Parse(text.AsSpan(token.Position, token.Length), token.Position, out var reference)) continue;
            if (reference.Row == 0)
            {
                bool left = i >= 2 && tokens[i - 1].Kind == FormulaTokenKind.Colon && IsColumn(text, tokens[i - 2]);
                bool right = i + 2 < tokens.Count && tokens[i + 1].Kind == FormulaTokenKind.Colon && IsColumn(text, tokens[i + 2]);
                if (!left && !right) continue;
            }
            result.Add(reference);
        }
        return result;
    }

    private static bool IsColumn(string text, FormulaToken token) => token.Kind == FormulaTokenKind.Word
        && Parse(text.AsSpan(token.Position, token.Length), token.Position, out var reference) && reference.Row == 0;

    private static bool Parse(ReadOnlySpan<char> word, int start, out Reference reference)
    {
        reference = default;
        int i = 0;
        bool fixedColumn = i < word.Length && word[i] == '$';
        if (fixedColumn) i++;
        int letters = i;
        long column = 0;
        while (i < word.Length && char.IsAsciiLetter(word[i]))
        {
            column = column * 26 + char.ToUpperInvariant(word[i++]) - 'A' + 1;
            if (column > (long)int.MaxValue + 1) return false;
        }
        if (i == letters) return false;
        bool fixedRow = i < word.Length && word[i] == '$';
        if (fixedRow) i++;
        int digits = i;
        long row = 0;
        while (i < word.Length && char.IsAsciiDigit(word[i]))
        {
            row = row * 10 + word[i++] - '0';
            if (row > int.MaxValue) return false;
        }
        if (i != word.Length || (digits != word.Length && row == 0) || (fixedRow && digits == word.Length)) return false;
        reference = new(start, word.Length, (int)(column - 1), (int)row, fixedColumn, fixedRow);
        return true;
    }
}
