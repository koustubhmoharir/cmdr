using Csvedit.Core.Formulas;

namespace Csvedit.Tui;

/// <summary>Text operations for completing functions and showing the enclosing call.</summary>
internal static class FormulaCompletion
{
    internal static (int Start, int Length, string Prefix) WordAt(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret, end = caret;
        while (start > 0 && IsWord(text[start - 1])) start--;
        while (end < text.Length && IsWord(text[end])) end++;
        return (start, end - start, text[start..caret]);
    }

    internal static (string Text, int Caret) Insert(string text, int caret, string name, string signature)
    {
        var word = WordAt(text, caret);
        int after = word.Start + word.Length;
        bool hasOpen = after < text.Length && text[after] == '(';
        string suffix = hasOpen ? "" : signature.EndsWith("()", StringComparison.Ordinal) ? "()" : "(";
        string result = text.Remove(word.Start, word.Length).Insert(word.Start, name + suffix);
        return (result, word.Start + name.Length + (hasOpen ? 1 : suffix.Length));
    }

    internal static string? EnclosingSignature(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var calls = new Stack<string?>();
        bool quoted = false;
        for (int i = 0; i < caret; i++)
        {
            char ch = text[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < caret && text[i + 1] == '"') { i++; continue; }
                quoted = !quoted;
                continue;
            }
            if (quoted) continue;
            if (ch == '(')
            {
                int end = i;
                while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
                int start = end;
                while (start > 0 && IsWord(text[start - 1])) start--;
                string name = text[start..end].ToUpperInvariant();
                calls.Push(FormulaFunctions.Signatures.TryGetValue(name, out string? signature) ? signature : null);
            }
            else if (ch == ')' && calls.Count > 0) calls.Pop();
        }
        return calls.FirstOrDefault(signature => signature is not null);
    }

    private static bool IsWord(char ch) => char.IsAsciiLetterOrDigit(ch) || ch == '$';
}
