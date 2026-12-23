using System.Collections.Immutable;
using System.Text;

namespace Scratchpad.Core;

/// <summary>
/// A scratchpad: the header and the blocks of its file. It is immutable, and pads that an edit makes share the blocks that the
/// edit did not change.
/// </summary>
/// <remarks>
/// An edit writes the source of the changed or added block only. The limit on the size of a file is not checked by edits;
/// reading the written text back does.
/// </remarks>
public sealed class Pad
{
    private readonly int _nextId;

    internal Pad(string header, string newline, ImmutableArray<PadBlock> blocks, int nextId)
    {
        Header = header;
        Newline = newline;
        Blocks = blocks;
        _nextId = nextId;
    }

    /// <summary>Everything before the first block, as written.</summary>
    public string Header { get; }

    /// <summary>The line break that edits write: the first of the file, else the platform's.</summary>
    public string Newline { get; }

    /// <summary>The blocks in file order; a later block is in front of an earlier one.</summary>
    public ImmutableArray<PadBlock> Blocks { get; }

    /// <summary>The text of the file, made on each call.</summary>
    public string Text
    {
        get
        {
            var text = new StringBuilder(Header);
            foreach (PadBlock block in Blocks)
            {
                text.Append(block.Source);
            }

            return text.ToString();
        }
    }

    /// <summary>A new scratchpad without a title.</summary>
    /// <param name="newline">A line feed, a carriage return and line feed, or a carriage return.</param>
    public static Pad Empty(string newline)
    {
        if (newline is not ("\n" or "\r\n" or "\r"))
        {
            throw new ArgumentException("This is not a line break.", nameof(newline));
        }

        return new Pad($":termex-scratchpad: 1{newline}:hardbreaks-option:{newline}", newline, ImmutableArray<PadBlock>.Empty, 1);
    }

    /// <summary>The scratchpad with the block of the same <see cref="PadBlock.Id"/> changed to <paramref name="changed"/>.</summary>
    /// <remarks>
    /// Of a change of place, size or column widths only those attribute values are written; of a change of content, the content.
    /// Empty lines between list items are not kept in a rewritten list. A rewritten grid gets <c>cols</c>, and <c>%header</c>
    /// when it has a header.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// No block has the id, the kind of the block differs, or a value cannot be written (see <see cref="Add"/>).
    /// </exception>
    public Pad With(PadBlock changed)
    {
        ArgumentNullException.ThrowIfNull(changed);

        int index = IndexOf(changed.Id);
        PadBlock old = Blocks[index];
        if (old.GetType() != changed.GetType())
        {
            throw new ArgumentException("A block keeps its kind.", nameof(changed));
        }

        string source = BlockWriter.Rewrite(old, BlockWriter.Checked(changed), Newline);

        // A list that another block follows needs an empty line, or it would go on.
        if (changed is ListBlock && index < Blocks.Length - 1)
        {
            source = EndingInBlankLine(source);
        }

        return source == old.Source ? this : new Pad(Header, Newline, Blocks.SetItem(index, AsRead(source, old.Id)), _nextId);
    }

    /// <summary>The scratchpad with a new block at the end, which gets a new id.</summary>
    /// <exception cref="ArgumentException">
    /// A coordinate or size outside <see cref="PadLimits"/>, a caption of more than one line, a list without items or with a level
    /// that jumps, a grid without columns, or with rows of different length.
    /// </exception>
    public Pad Add(PadBlock block)
    {
        string source = BlockWriter.Write(BlockWriter.Checked(block), Newline);
        string header = Header;
        ImmutableArray<PadBlock> blocks = Blocks;
        if (blocks.IsEmpty)
        {
            header = EndingInBlankLine(header);
        }
        else
        {
            PadBlock last = blocks[^1];
            blocks = blocks.SetItem(blocks.Length - 1, last with { Source = EndingInBlankLine(last.Source) });
        }

        return new Pad(header, Newline, blocks.Add(AsRead(source, _nextId)), _nextId + 1);
    }

    /// <summary>The scratchpad without the block of an id.</summary>
    /// <exception cref="ArgumentException">No block has the id.</exception>
    public Pad Remove(int id) => new(Header, Newline, Blocks.RemoveAt(IndexOf(id)), _nextId);

    /// <summary>The block as a reader of its source gets it.</summary>
    private static PadBlock AsRead(string source, int id) =>
        BlockSyntax.Read(new SourceLines(source), 0).Block with { Id = id, Source = source };

    private int IndexOf(int id)
    {
        for (int index = 0; index < Blocks.Length; index++)
        {
            if (Blocks[index].Id == id)
            {
                return index;
            }
        }

        throw new ArgumentException("No block has this id.", nameof(id));
    }

    private string EndingInBlankLine(string text)
    {
        while (!EndsInBlankLine(text))
        {
            text += Newline;
        }

        return text;
    }

    private static bool EndsInBlankLine(string text)
    {
        ReadOnlySpan<char> rest = text;
        if (rest.EndsWith("\r\n"))
        {
            rest = rest[..^2];
        }
        else if (rest.EndsWith("\n") || rest.EndsWith("\r"))
        {
            rest = rest[..^1];
        }
        else
        {
            return false;
        }

        int start = rest.LastIndexOfAny('\r', '\n');
        return start >= 0 && !rest[(start + 1)..].ContainsAnyExcept(" \t\f\v");
    }
}
