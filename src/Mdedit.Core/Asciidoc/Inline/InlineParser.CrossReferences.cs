using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Cross references, <c>&lt;&lt;id,text&gt;&gt;</c> and <c>xref:target[text]</c>: where they go by Asciidoctor's rules, and the
/// text of one that has none.
/// </summary>
internal sealed partial class InlineParser
{
    /// <summary>The extensions of an AsciiDoc source file.</summary>
    internal static readonly string[] Extensions = [".adoc", ".asciidoc", ".asc", ".ad", ".txt"];

    private void CrossReferences()
    {
        if (_text.Match.Contains("<<", StringComparison.Ordinal))
        {
            AngleReferences();
        }

        if (_text.Match.Contains("xref:", StringComparison.Ordinal))
        {
            ReferenceMacros();
        }
    }

    private static bool StartsReference(char c) => Chars.IsWord(c) || c is '#' or '/' or '.' or ':' or '{';

    private void AngleReferences()
    {
        string match = _text.Match;
        int[] ends = NextIndex(match, static (text, index) => text.AsSpan(index).StartsWith(">>"));
        int[] commas = NextIndex(match, static (text, index) => text[index] == ',');
        int position = 0;
        foreach (int start in Occurrences(match, "<<"))
        {
            int content = start + 2;
            if (start < position || content + 1 >= match.Length || !StartsReference(match[content]))
            {
                continue;
            }

            int close = ends[content + 1];
            if (close < 0 || Escaped(match, start))
            {
                continue;
            }

            position = close + 2;
            int comma = commas[content];
            bool named = comma >= 0 && comma < close;
            int text = named ? comma + 1 : close;
            while (text < close && Chars.IsSpace(match[text]))
            {
                text++;
            }

            Reference(_text.Target(content, named ? comma : close), macro: false, start, text, close, close + 2);
        }

        _text.Apply();
    }

    private void ReferenceMacros()
    {
        string match = _text.Match;
        int[] opens = NextIndex(match, static (text, index) => text[index] == '[');
        int[] brackets = NextCloseBracket(match);
        int position = 0;
        foreach (int start in Occurrences(match, "xref:"))
        {
            int target = start + 5;
            if (start < position || target >= match.Length || !StartsReference(match[target]))
            {
                continue;
            }

            int open = opens[target];
            int close = open >= 0 ? brackets[open + 1] : -1;
            if (close < 0 || Escaped(match, start))
            {
                continue;
            }

            position = close + 1;
            (int from, int to) = LinkText(open + 1, close);
            Reference(_text.Target(target, open), macro: true, start, from, to, close + 1);
        }

        _text.Apply();
    }

    /// <summary>Makes the construct <c>[start, end)</c> a link to what <paramref name="id"/> names.</summary>
    /// <param name="id">The target as written.</param>
    /// <param name="macro">Whether it is the <c>xref:</c> form.</param>
    /// <param name="start">The start of the construct.</param>
    /// <param name="textFrom">The start of its text.</param>
    /// <param name="textTo">The end of its text; equal to <paramref name="textFrom"/> when it has none.</param>
    /// <param name="end">The end of the construct.</param>
    private void Reference(string id, bool macro, int start, int textFrom, int textTo, int end)
    {
        (string url, string? shown) = Resolve(id, macro);
        if (textFrom < textTo)
        {
            TextLink(url, start, textFrom, textTo, end);
            return;
        }

        Atom[] text = Generated(shown!, start);
        int link = AddLink(url, start, end, autolink: false);
        for (int index = 0; index < text.Length; index++)
        {
            text[index].Link = link;
            text[index].Flags |= InlineStyle.Link;
        }

        _text.Insert(start, text);
        _text.Hide(start, end);
    }

    /// <summary>The destination of a cross reference and the text shown when it gives none.</summary>
    private (string Url, string Text) Resolve(string id, bool macro)
    {
        int hash = id.IndexOf('#');
        if (hash == 0)
        {
            return (id, TextOf(id[1..]));
        }

        if (hash > 0)
        {
            string path = id[..hash];
            string fragment = id[(hash + 1)..];
            string file = SourceFile(path, macro);
            return (fragment.Length > 0 ? file + "#" + fragment : file, file);
        }

        if (macro)
        {
            if (id.EndsWith(".adoc", StringComparison.Ordinal) || HasExtension(id))
            {
                return (id, id);
            }
        }

        if (!_catalog.Contains(id) && (id.Contains(' ') || id.ToLowerInvariant() != id) && _catalog.ByText(id) is { } found)
        {
            id = found;
        }

        return ("#" + id, TextOf(id));
    }

    private string TextOf(string id) => _catalog.Text(id) ?? $"[{id}]";

    /// <summary>
    /// The file a path before a <c>#</c> names: a path without an extension is a source document (for the <c>xref:</c> form only
    /// when it has none; for the other also when its extension is not an AsciiDoc one, which Asciidoctor keeps as part of the name).
    /// </summary>
    private static string SourceFile(string path, bool macro)
    {
        bool source = Extensions.Any(extension => path.EndsWith(extension, StringComparison.Ordinal));
        bool complete = macro ? HasExtension(path) : source;
        return complete ? path : path + ".adoc";
    }

    private static bool HasExtension(string path)
    {
        int name = path.LastIndexOf('/') + 1;
        return path.LastIndexOf('.') > name;
    }
}
