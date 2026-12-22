using System.Collections.Immutable;
using System.Text;
using Mdedit.Core.Asciidoc;

namespace Scratchpad.Core;

/// <summary>
/// Reads a scratchpad. A text is one only when everything in it can be kept: a header with <c>:termex-scratchpad: 1</c> and
/// blocks, each with its place.
/// </summary>
public static class PadReader
{
    private const string Marker = "termex-scratchpad";

    /// <summary>Reads a text; the result is the scratchpad or the first reason why it is none.</summary>
    public static PadReadResult Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > PadLimits.MaxBytes || Encoding.UTF8.GetByteCount(text) > PadLimits.MaxBytes)
        {
            return new PadReadResult(new PadFormatError(1, "The scratchpad is larger than 1 MB"));
        }

        try
        {
            return new PadReadResult(ReadPad(text));
        }
        catch (PadSyntaxException error)
        {
            return new PadReadResult(new PadFormatError(error.Line + 1, error.Message));
        }
    }

    /// <summary>
    /// Whether the header in the start of a file names the scratchpad's attribute. Such a file is read with <see cref="Read"/>,
    /// which can still find that it is no scratchpad.
    /// </summary>
    /// <param name="start">The first characters of the file; 4 KB are enough.</param>
    public static bool HasMarker(string start)
    {
        ArgumentNullException.ThrowIfNull(start);

        var lines = new SourceLines(start);
        int index = 0;
        while (index < lines.Count && lines.IsBlank(index))
        {
            index++;
        }

        for (; index < lines.Count && !lines.IsBlank(index); index++)
        {
            if (TryEntry(lines.Content(index), out string name, out _, out bool unset) && name == Marker && !unset)
            {
                return true;
            }
        }

        return false;
    }

    private static Pad ReadPad(string text)
    {
        if (!HasMarker(text))
        {
            throw new PadSyntaxException(0, $"The header has no :{Marker}: attribute");
        }

        var lines = new SourceLines(text);
        int index = Header(lines);
        string header = text[..lines.Offset(index)];
        var blocks = ImmutableArray.CreateBuilder<PadBlock>();
        while (index < lines.Count)
        {
            ReadBlock read = BlockSyntax.Read(lines, index);
            string source = text[lines.Offset(index)..lines.Offset(read.Next)];
            blocks.Add(read.Block with { Id = blocks.Count + 1, Source = source });
            index = read.Next;
        }

        return new Pad(header, SourceLines.FirstBreak(text) ?? Environment.NewLine, blocks.ToImmutable(), blocks.Count + 1);
    }

    /// <summary>Reads the header and the blank lines after it; returns the line of the first block.</summary>
    private static int Header(SourceLines lines)
    {
        int index = 0;
        while (index < lines.Count && lines.IsBlank(index))
        {
            index++;
        }

        if (index < lines.Count && LineRules.TryAtxTitle(lines.Content(index), out int level, out _, out _)
            && level == 0 && lines.Content(index)[0] == '=')
        {
            index++;
        }

        string? version = null;
        int versionLine = 0;
        for (; index < lines.Count && !lines.IsBlank(index); index++)
        {
            ReadOnlySpan<char> line = lines.Content(index);
            if (LineRules.IsLineComment(line))
            {
                continue;
            }

            if (!TryEntry(line, out string name, out string value, out bool unset))
            {
                throw new PadSyntaxException(index, "This line is not part of the header");
            }

            if (name == Marker)
            {
                (version, versionLine) = unset ? (null, 0) : (value, index);
            }

            // A value that ends in a backslash or a plus sign goes on in the next line.
            if (value.EndsWith(" \\", StringComparison.Ordinal) || value.EndsWith(" +", StringComparison.Ordinal))
            {
                string mark = value[^2..];
                while (index + 1 < lines.Count && !lines.IsBlank(index + 1))
                {
                    index++;
                    if (!lines.Content(index).EndsWith(mark))
                    {
                        break;
                    }
                }
            }
        }

        if (version != "1")
        {
            throw new PadSyntaxException(
                versionLine,
                version is null ? $"The header has no :{Marker}: attribute"
                : version.Length == 0 ? "The scratchpad has no version"
                : $"The scratchpad has version {(version.Length > 20 ? version[..20] + "…" : version)}; this termex reads version 1");
        }

        while (index < lines.Count && lines.IsBlank(index))
        {
            index++;
        }

        return index;
    }

    /// <summary>An attribute entry, <c>:name: value</c>, <c>:name!:</c> or <c>:!name:</c>.</summary>
    private static bool TryEntry(ReadOnlySpan<char> line, out string name, out string value, out bool unset)
    {
        name = string.Empty;
        value = string.Empty;
        unset = false;
        if (line.Length < 3 || line[0] != ':')
        {
            return false;
        }

        int start = line[1] == '!' ? 2 : 1;
        if (start >= line.Length || !Chars.IsWord(line[start]))
        {
            return false;
        }

        int colon = line[start..].IndexOf(':');
        if (colon < 0)
        {
            return false;
        }

        int after = start + colon + 1;
        if (after < line.Length && !Chars.IsBlank(line[after]))
        {
            return false;
        }

        ReadOnlySpan<char> written = line.Slice(start, colon);
        unset = start == 2 || written[^1] == '!';

        // As Asciidoctor does: in lower case, without the characters that are no part of a name.
        var letters = new StringBuilder(written.Length);
        foreach (char c in written)
        {
            if (Chars.IsWord(c) || c == '-')
            {
                letters.Append(char.ToLowerInvariant(c));
            }
        }

        name = letters.ToString();
        value = line[after..].TrimStart(" \t").ToString();
        return true;
    }
}
