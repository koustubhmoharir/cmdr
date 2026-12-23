using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>What the lines of a block of inline text are read with.</summary>
internal sealed record InlineOptions
{
    public required DocumentAttributes Attributes { get; init; }

    /// <summary>The style of all the text.</summary>
    public InlineStyle Flags { get; init; }

    public bool HardBreaks { get; init; }

    public bool KeepIndent { get; init; }

    public bool Bibliography { get; init; }

    public bool BlockImage { get; init; }

    /// <summary>The substitutions the text goes through.</summary>
    public Substitutions Subs { get; init; } = Substitutions.Normal;

    /// <summary>
    /// Whether the text is a title that a section id is made of: what Asciidoctor turns into a tag or a character reference
    /// there is left out.
    /// </summary>
    public bool ForId { get; init; }

    /// <summary>Whether the text is a further copy of a repeated table cell, whose counters count again.</summary>
    public bool Repeated { get; init; }
}

/// <summary>
/// Reads the inline text of one block with the substitutions of Asciidoctor, in its order: passthroughs, quoted text,
/// attribute references, character references and escapes, macros, line breaks. Each is a pass over the atoms of the text
/// that hides markup and styles what it marks, so every shown character keeps its source offset. No pass changes the text for
/// the look of it: quotes, dashes and symbols are shown as written.
/// </summary>
/// <remarks>
/// Each pass finds where a construct could end with a table made once for the pass, so the time is linear in the length of the
/// text whatever it holds.
/// </remarks>
internal sealed partial class InlineParser
{
    private readonly string _source;
    private readonly Catalog _catalog;
    private readonly List<InlineSpan> _spans = [];
    private readonly List<LinkInfo> _links = [];
    private InlineText _text = new([]);
    private InlineOptions _options = null!;

    /// <param name="source">The whole source text.</param>
    /// <param name="catalog">The ids and reference texts that cross references resolve with, and the counters of the document.</param>
    public InlineParser(string source, Catalog catalog)
    {
        _source = source;
        _catalog = catalog;
    }

    /// <summary>The links found since <see cref="StartBlock"/>, in id order.</summary>
    public ImmutableArray<LinkInfo> Links => _links.ToImmutableArray();

    /// <summary>The inline containers found since <see cref="StartBlock"/>, outermost first in document order, with offsets in the document.</summary>
    public IEnumerable<InlineSpan> Spans => _spans.OrderBy(span => span.OuterStart).ThenByDescending(span => span.OuterEnd);

    /// <summary>Forgets the links and containers: the next text is of another block.</summary>
    public void StartBlock()
    {
        _spans.Clear();
        _links.Clear();
    }

    /// <summary>The atoms of the lines of a block, after all substitutions.</summary>
    public InlineText Parse(IReadOnlyList<Line> lines, InlineOptions options)
    {
        _options = options;
        _text = new InlineText(Atoms(lines, options.KeepIndent));
        if (options.BlockImage)
        {
            // A block macro's target is not formatted: only its references are replaced before the macro is read.
            References();
            Images();
            return _text;
        }

        // Asciidoctor takes passthroughs out only where macros are substituted.
        Substitutions subs = options.Subs;
        if (subs.HasFlag(Substitutions.Macros))
        {
            Passthroughs();
        }

        if (subs.HasFlag(Substitutions.Quotes))
        {
            QuotedText();
        }

        if (subs.HasFlag(Substitutions.Attributes))
        {
            References();
        }

        if (subs.HasFlag(Substitutions.Replacements))
        {
            Replacements();
        }

        if (subs.HasFlag(Substitutions.Macros))
        {
            Macros();
        }

        HardBreaks();
        return _text;
    }

    /// <summary>How many spans and links have been found, for <see cref="Forget"/>.</summary>
    public (int Spans, int Links) Found => (_spans.Count, _links.Count);

    /// <summary>Forgets the spans and links found since <see cref="Found"/> gave <paramref name="found"/>.</summary>
    public void Forget((int Spans, int Links) found)
    {
        _spans.RemoveRange(found.Spans, _spans.Count - found.Spans);
        _links.RemoveRange(found.Links, _links.Count - found.Links);
    }

    /// <summary>The text the lines show: what a section id and a cross reference are made of.</summary>
    public string PlainText(IReadOnlyList<Line> lines, InlineOptions options)
    {
        InlineText text = Parse(lines, options);
        return text.Shown(0, text.Count).Replace('\n', ' ').Trim();
    }

    /// <summary>
    /// The atoms of the source lines, a line break between lines of different source lines. A comment or a conditional among the
    /// lines is kept as written, dim, on a line of its own.
    /// </summary>
    private Atom[] Atoms(IReadOnlyList<Line> lines, bool keepIndent)
    {
        var atoms = new List<Atom>();
        bool previousAside = false;
        for (int index = 0; index < lines.Count; index++)
        {
            Line line = lines[index];
            bool aside = !keepIndent && LineRules.IsAside(_source.AsSpan(line.Start, line.Length))
                && (index == 0 || lines[index - 1].Break != line.Break);
            bool joined = index > 0 && lines[index - 1].Break == line.Break;
            if (index > 0 && !joined)
            {
                Atom lineBreak = Atom.Source('\n', lines[index - 1].Break);
                lineBreak.HardBreak = aside || previousAside;
                atoms.Add(lineBreak);
            }

            int start = keepIndent || joined ? line.Start : line.Start + Chars.Blanks(_source.AsSpan(line.Start, line.Length));
            for (int offset = start; offset < line.End; offset++)
            {
                Atom atom = Atom.Source(_source[offset], offset);
                if (aside)
                {
                    atom.Match = Atom.Protected;
                    atom.Role = StyleRole.Html;
                }

                atoms.Add(atom);
            }

            previousAside = aside;
        }

        return [.. atoms];
    }

    /// <summary>A trailing <c> +</c> keeps its line break, as does the <c>hardbreaks</c> option.</summary>
    private void HardBreaks()
    {
        int lineStart = 0;
        for (int index = 0; index <= _text.Count; index++)
        {
            if (index < _text.Count && _text[index].Char != '\n')
            {
                continue;
            }

            bool marked = _options.Subs.HasFlag(Substitutions.PostReplacements)
                && index - 2 >= lineStart && _text[index - 1].Match == '+' && _text[index - 2].Match == ' ';
            if (marked)
            {
                _text.Hide(index - 2, index);
            }

            if (index < _text.Count && (marked || _options.HardBreaks))
            {
                _text[index].HardBreak = true;
            }

            lineStart = index + 1;
        }

        _text.Apply();
    }

    /// <summary>Records an inline container from atom positions: the construct is <c>[from, to)</c>, its content <c>[inner, innerEnd)</c>.</summary>
    private void Span(InlineSpanKind kind, int from, int inner, int innerEnd, int to)
    {
        if (inner >= innerEnd)
        {
            return;
        }

        int outerStart = _text[from].Offset;
        int innerStart = _text[inner].Offset;
        int contentEnd = _text[innerEnd - 1].End;
        int outerEnd = _text[to - 1].End;
        if (outerStart < 0 || innerStart < outerStart || contentEnd < innerStart || outerEnd < contentEnd || outerEnd > _source.Length)
        {
            return;
        }

        _spans.Add(new InlineSpan(kind, outerStart, outerEnd, innerStart, contentEnd, _source[outerStart..innerStart], _source[contentEnd..outerEnd]));
    }

    /// <summary>Generated atoms that all stand at the offset of the construct that starts at atom <paramref name="construct"/>.</summary>
    private Atom[] Generated(string text, int construct)
    {
        Atom origin = _text[construct];
        var atoms = new Atom[text.Length];
        for (int index = 0; index < atoms.Length; index++)
        {
            atoms[index] = origin with { Char = text[index], Match = Atom.Protected, End = origin.Offset + 1, HardBreak = false };
        }

        return atoms;
    }

    /// <summary>
    /// For each position, the first position at or after it where <paramref name="ends"/> holds, or -1. One table serves a whole
    /// pass, so that constructs that are never closed cost no more than closed ones.
    /// </summary>
    private static int[] NextIndex(string text, Func<string, int, bool> ends)
    {
        var next = new int[text.Length + 1];
        next[text.Length] = -1;
        for (int index = text.Length - 1; index >= 0; index--)
        {
            next[index] = ends(text, index) ? index : next[index + 1];
        }

        return next;
    }

    /// <summary>The next <c>]</c> that no backslash precedes: the end of a macro's brackets.</summary>
    private static int[] NextCloseBracket(string text) =>
        NextIndex(text, static (value, index) => value[index] == ']' && (index == 0 || value[index - 1] != '\\'));

    /// <summary>Hides the backslashes of <c>\]</c> in a macro's text.</summary>
    private void UnescapeBrackets(int from, int to)
    {
        for (int index = from; index + 1 < to; index++)
        {
            if (_text[index].Match == '\\' && _text[index + 1].Match == ']')
            {
                _text.Hide(index, index + 1);
            }
        }
    }

    /// <summary>Hides the backslash before a construct when there is one; the construct then stays as written.</summary>
    private bool Escaped(string match, int construct)
    {
        if (construct == 0 || match[construct - 1] != '\\')
        {
            return false;
        }

        _text.Hide(construct - 1, construct);
        return true;
    }
}
