using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// One character of a block's inline text while the substitutions run over it: what it shows, what the rules see in it and
/// where it comes from.
/// </summary>
internal struct Atom
{
    /// <summary>Seen by the rules in place of markup that has been taken: it bounds a word, as Asciidoctor's tags do.</summary>
    public const char Markup = '\u0001';

    /// <summary>Seen by the rules in place of text that no later rule may read as markup.</summary>
    public const char Protected = '\u0002';

    /// <summary>Seen by the rules in place of the delimiters of a passthrough, which do not end an address.</summary>
    public const char Delimiter = '\u0003';

    /// <summary>The offset of a character that is generated.</summary>
    public const int Generated = -1;

    /// <summary>The character shown.</summary>
    public char Char;

    /// <summary>The character the rules see: <see cref="Char"/>, or one of the marks above.</summary>
    public char Match;

    /// <summary>The offset of the source character, or of the construct that generated it, or <see cref="Generated"/>.</summary>
    public int Offset;

    /// <summary>The offset after the source that the character stands for.</summary>
    public int End;

    public InlineStyle Flags;

    public StyleRole Role;

    /// <summary>The id of the link the character is in, or -1.</summary>
    public int Link;

    /// <summary>For a line break: whether it is kept.</summary>
    public bool HardBreak;

    /// <summary>Whether the character has been taken as markup and is not shown.</summary>
    public readonly bool IsHidden => Match is Markup or Delimiter;

    /// <summary>A character of the source.</summary>
    public static Atom Source(char c, int offset) =>
        new() { Char = c, Match = c, Offset = offset, End = offset + 1, Role = StyleRole.Body, Link = -1 };
}

/// <summary>
/// The text of one block as atoms. The rules hide and restyle atoms where they are; what they add is collected and put in
/// place after each pass, so that positions hold while a pass runs.
/// </summary>
internal sealed class InlineText
{
    private readonly List<(int At, int Removed, Atom[] Atoms)> _insertions = [];
    private Atom[] _atoms;
    private string? _match;

    public InlineText(Atom[] atoms) => _atoms = atoms;

    public int Count => _atoms.Length;

    public ref Atom this[int index] => ref _atoms[index];

    /// <summary>
    /// What the rules see, as one string. It is kept until <see cref="Apply"/>, so a pass reads the text as it was when the pass
    /// started.
    /// </summary>
    public string Match => _match ??= string.Create(_atoms.Length, _atoms, static (span, atoms) =>
    {
        for (int index = 0; index < span.Length; index++)
        {
            span[index] = atoms[index].Match;
        }
    });

    /// <summary>Takes <c>[from, to)</c> as markup.</summary>
    public void Hide(int from, int to, char mark = Atom.Markup)
    {
        for (int index = from; index < to; index++)
        {
            _atoms[index].Match = mark;
        }
    }

    /// <summary>Keeps <c>[from, to)</c> from being read as markup.</summary>
    public void Protect(int from, int to)
    {
        for (int index = from; index < to; index++)
        {
            if (!_atoms[index].IsHidden)
            {
                _atoms[index].Match = Atom.Protected;
            }
        }
    }

    /// <summary>Adds a style to <c>[from, to)</c>.</summary>
    public void Style(int from, int to, InlineStyle flags)
    {
        for (int index = from; index < to; index++)
        {
            _atoms[index].Flags |= flags;
        }
    }

    /// <summary>The shown characters of <c>[from, to)</c>.</summary>
    public string Shown(int from, int to)
    {
        var text = new char[Math.Max(0, to - from)];
        int length = 0;
        for (int index = from; index < to; index++)
        {
            if (!_atoms[index].IsHidden)
            {
                text[length++] = _atoms[index].Char;
            }
        }

        return new string(text, 0, length);
    }

    /// <summary>
    /// The characters of <c>[from, to)</c> as the target of a link: those shown, and the marks of quoted text. Asciidoctor pairs the
    /// marks of a target too, as the underscores of two targets on one line, and drops them from the address; the link would then
    /// go nowhere, so here they stay in it.
    /// </summary>
    public string Target(int from, int to)
    {
        var text = new char[Math.Max(0, to - from)];
        int length = 0;
        for (int index = from; index < to; index++)
        {
            if (!_atoms[index].IsHidden || (_atoms[index].Match == Atom.Markup && _atoms[index].Char is ('*' or '_' or '`' or '#')))
            {
                text[length++] = _atoms[index].Char;
            }
        }

        return new string(text, 0, length);
    }

    /// <summary>Puts atoms before the atom at <paramref name="at"/> at the next <see cref="Apply"/>.</summary>
    public void Insert(int at, Atom[] atoms) => _insertions.Add((at, 0, atoms));

    /// <summary>Puts atoms in place of <c>[from, to)</c> at the next <see cref="Apply"/>. Replaced ranges must not overlap.</summary>
    public void Replace(int from, int to, Atom[] atoms) => _insertions.Add((from, to - from, atoms));

    /// <summary>Ends a pass: puts the added atoms in place and forgets <see cref="Match"/>.</summary>
    public void Apply()
    {
        _match = null;
        if (_insertions.Count == 0)
        {
            return;
        }

        // A stable sort: atoms added at one place stay in the order they were added.
        var ordered = _insertions.OrderBy(insertion => insertion.At).ToList();
        var result = new Atom[_atoms.Length + ordered.Sum(insertion => insertion.Atoms.Length - insertion.Removed)];
        int copied = 0;
        int length = 0;
        foreach ((int at, int removed, Atom[] atoms) in ordered)
        {
            Array.Copy(_atoms, copied, result, length, at - copied);
            length += at - copied;
            copied = at + removed;
            atoms.CopyTo(result, length);
            length += atoms.Length;
        }

        Array.Copy(_atoms, copied, result, length, _atoms.Length - copied);
        _atoms = result;
        _insertions.Clear();
    }
}
