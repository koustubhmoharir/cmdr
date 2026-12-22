using System.Collections.Immutable;
using System.Text;

namespace Scratchpad.Core.Tests;

/// <summary>Random scratchpads of nasty texts, from a seed.</summary>
internal sealed class RandomPads
{
    /// <summary>Texts that AsciiDoc could read as something else, and characters that are easy to lose.</summary>
    public static readonly string[] Nasty =
    [
        "", " ", "  x", "x  ", "\t", "a\tb", "* x", "** y", "*", "- z", ". a", ".. b", "...", "1. one", "a. two", "iv) x", "<1> c", "<.> d",
        "\u2022  e", "term:: def", "a;; b", "a::{empty} b", "c:: d;; e::", "x::{empty}", "x::", ";;", "+", "// c", "//", "////", "///", "[x]", "[]", "[[a]]", "[source,cs]", "[", "]",
        ".Title", "..x", ".", ". ", ":a: b", ":!a:", "ifdef::x[]", "ifndef::x[y]", "endif::[]", "include::a.adoc[]", "\\ifdef::x[]",
        "ifeval::[1 == 2]", "ifdef::x[", "image::a.png[]", "toc::[]", "----", "....", "====", "===", "=====", "****", "*****", "___", "____",
        "++++", "--", "```", "```cs", "````", "|===", "|====", "!===", ",===", ":===", "|", "||", "a|b", "|a", "a|", "\\|", "\\",
        "a\\", "a\\|b", "\\\\|", "{empty}", "{empty}* x", "{empty}{empty}", " {empty}", "x {empty}", "{empty} ", "{empty}x", "> q", "\"q",
        "-- me", "NOTE: n", "= t", "== s", "# h", "'''", "<<<", "---", "***", "* * *", "* *", "- - -", "_ _ _", "2+", "a", "x 2+", "x a",
        "3*", ".^", "<", "^.>", "2.3+^.>s", "1,2", "price", "*bold*", "`code`", "_e_", "[ ] task", "[x] done", "\U0001F600",
        "\U0001F468\u200D\U0001F469\u200D\U0001F467", "e\u0301", "\u0301", "\0", "\u0001", "\f", "\v", "\u00a0", "\u2028", "\u3000",
        "\uFEFF", "\u0085", "\u001e", "C:\\x", "{x}", "+++", "pass:[x]", "a +", " +", "link:x[]", "https://x.y", "<<a>>", "((i))",
        "footnote:[x]", "'", "\"", "#", "=", "~", "!", "+++", "~~~", "^^", "==",
    ];

    private readonly Random _random;
    private readonly string[] _corpus;

    public RandomPads(int seed, string[]? corpus = null)
    {
        _random = new Random(seed);
        _corpus = corpus ?? Nasty;
    }

    public int Next(int maximum) => _random.Next(maximum);

    public string Line()
    {
        var line = new StringBuilder(Pick());
        while (Next(3) == 0)
        {
            line.Append(Next(2) == 0 ? " " : string.Empty).Append(Pick());
        }

        return line.ToString();

        string Pick() => _corpus[Next(_corpus.Length)];
    }

    public string Text() => string.Join('\n', Enumerable.Range(0, Next(4) == 0 ? 2 + Next(3) : 1).Select(_ => Line()));

    public PadBlock Block()
    {
        PadBlock block = Next(3) switch
        {
            0 => new TextBlock { Content = Next(5) == 0 ? string.Empty : Text() },
            1 => List(),
            _ => Grid(),
        };
        return block with
        {
            Caption = Next(2) == 0 ? null : Line(),
            X = Next(2001) - 1000,
            Y = Next(2001) - 1000,
            Width = Next(2) == 0 ? null : 3 + Next(100),
            Height = Next(3) == 0 ? 3 + Next(100) : null,
        };
    }

    public Pad Pad(string newline = "\n")
    {
        Pad pad = Core.Pad.Empty(newline);
        int count = 1 + Next(5);
        for (int block = 0; block < count; block++)
        {
            pad = pad.Add(Block());
        }

        return pad;
    }

    private ListBlock List()
    {
        var items = ImmutableArray.CreateBuilder<ListItem>();
        int level = -1;
        int count = 1 + Next(5);
        for (int item = 0; item < count; item++)
        {
            level = Next(level + 2);
            items.Add(new ListItem(level, Text()));
        }

        return new ListBlock { Items = items.ToImmutable() };
    }

    private GridBlock Grid()
    {
        int columns = 1 + Next(4);
        ImmutableArray<int?> widths =
            [.. Enumerable.Range(0, columns).Select(_ => Next(2) == 0 ? (int?)null : 1 + Next(30))];
        ImmutableArray<ImmutableArray<string>> rows =
            [.. Enumerable.Range(0, Next(4)).Select(_ => Enumerable.Range(0, columns).Select(_ => Next(5) == 0 ? string.Empty : Text()).ToImmutableArray())];
        return new GridBlock { ColumnWidths = widths, Rows = rows, HasHeader = Next(2) == 0 };
    }
}
