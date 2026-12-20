namespace Termex;

/// <summary>Pairs multiline braces before a server is available. Offsets use the source buffer's UTF-16 units.</summary>
internal static class LocalFolds
{
    internal static IEnumerable<(int Brace, int End)> Find(string text, string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".cs" or ".go" or ".ts" or ".tsx" or ".mts" or ".cts")) yield break;
        var stack = new Stack<int>();
        int lastBreak = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '\r' or '\n') lastBreak = i;
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i + 1 < text.Length && text[i + 1] is not ('\r' or '\n')) i++;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) yield break;
                while (i < end + 1)
                    if (text[++i] is '\r' or '\n') lastBreak = i;
            }
            else if (c is '"' or '\'' or '`')
            {
                i = SkipString(text, i, ext, ref lastBreak);
            }
            else if (c == '{') stack.Push(i);
            else if (c == '}' && stack.TryPop(out int brace) && brace < lastBreak)
                yield return (brace, i + 1);
        }
    }

    private static int SkipString(string text, int start, string ext, ref int lastBreak)
    {
        char quote = text[start];
        int delimiter = 1;
        bool verbatim = false;
        if (ext == ".cs" && quote == '"')
        {
            while (start + delimiter < text.Length && text[start + delimiter] == '"') delimiter++;
            if (delimiter < 3) delimiter = 1;
            verbatim = start > 0 && text[start - 1] == '@' ||
                start > 1 && text[start - 1] == '$' && text[start - 2] == '@';
        }

        bool raw = quote == '`' && ext == ".go" || delimiter > 1;
        for (int i = start + delimiter; i < text.Length; i++)
        {
            if (text[i] is '\r' or '\n')
            {
                lastBreak = i;
                if (!raw && !verbatim && quote != '`') return i;
            }
            if (!verbatim && !raw && text[i] == '\\') { i++; continue; }
            if (text[i] != quote) continue;
            if (verbatim && i + 1 < text.Length && text[i + 1] == quote) { i++; continue; }
            int count = 1;
            while (count < delimiter && i + count < text.Length && text[i + count] == quote) count++;
            if (count == delimiter) return i + count - 1;
        }
        return text.Length;
    }
}
