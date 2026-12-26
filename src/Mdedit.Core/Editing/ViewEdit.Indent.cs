using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

public static partial class ViewEdit
{
    /// <summary>Plans a list indentation or an indentation within a fenced code body. Null leaves the key to its usual handler.</summary>
    public static ViewEditResult? Indent(RenderDocument doc, int caret, bool backwards, bool backspace)
    {
        if (EditSite.Find(doc, caret) is not { } site) return null;
        RenderBlock block = doc.Blocks[site.BlockIndex];
        string text = doc.Text;
        if (block.Kind == BlockKind.Code && !backspace)
        {
            return IndentCode(doc, block, caret, backwards);
        }
        if (block.Kind != BlockKind.Paragraph || block.Containers.Length == 0 || !IsItem(block.Containers[^1])) return null;
        if (backspace && (site.Run != 0 || caret != FirstTextStart(doc, block) || !block.IsFirstInItem)) return null;
        var shapes = BlockShape.Of(doc);
        int depth = block.Containers.Length - 1;
        int id = shapes[site.BlockIndex].Containers[depth].Identity;
        int first = site.BlockIndex;
        while (first > 0 && shapes[first - 1].Containers.Length > depth && shapes[first - 1].Containers[depth].Identity == id) first--;
        int last = site.BlockIndex;
        while (last + 1 < shapes.Length && shapes[last + 1].Containers.Length > depth && shapes[last + 1].Containers[depth].Identity == id) last++;
        int start = LineStart(text, ItemMarkerStart(doc, doc.Blocks[first]));
        int end = doc.Blocks[last].End;
        while (end < text.Length && text[end] != '\n') end++;
        if (end < text.Length) end++;
        string lineText = SourceLine(text, start);
        Match marker = Regex.Match(lineText, @"^( *)(?:[-+*]|\d{1,9}[.)])[ \t]+");
        if (!marker.Success) return null;
        int oldIndent = marker.Groups[1].Length;
        int amount;
        if (!backwards)
        {
            if (first == 0 || shapes[first - 1].Containers.Length <= depth || shapes[first - 1].Containers.Take(depth).Select(c => c.Identity).SequenceEqual(shapes[first].Containers.Take(depth).Select(c => c.Identity)) == false) return new ViewEditResult.Refusal(string.Empty);
            int prev = first - 1;
            int previousId = shapes[prev].Containers[depth].Identity;
            while (prev > 0 && shapes[prev - 1].Containers.Length > depth && shapes[prev - 1].Containers[depth].Identity == previousId) prev--;
            int prevStart = LineStart(text, ItemMarkerStart(doc, doc.Blocks[prev]));
            Match previousMarker = Regex.Match(SourceLine(text, prevStart), @"^( *)(?:[-+*]|\d{1,9}[.)])[ \t]+");
            if (!previousMarker.Success || previousMarker.Groups[1].Length != oldIndent) return new ViewEditResult.Refusal(string.Empty);
            amount = previousMarker.Length - oldIndent;
        }
        else
        {
            if (depth == 0)
            {
                if (!backspace) return new ViewEditResult.Refusal(string.Empty);
                int markerLength = marker.Length - oldIndent;
                int markerAt = start + oldIndent;
                string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                foreach (string separator in new[] { string.Empty, start > 0 ? newline : string.Empty })
                {
                    string prefix = separator + new string(' ', oldIndent);
                    string unwrapped = text[..start] + prefix + text[(markerAt + markerLength)..];
                    var unwrappedShapes = BlockShape.Of(RenderDocument.Parse(unwrapped));
                    if (unwrappedShapes.Length != shapes.Length) continue;
                    bool valid = true;
                    for (int i = 0; i < shapes.Length; i++)
                    {
                        int expected = shapes[i].Containers.Length - (i >= first && i <= last ? 1 : 0);
                        if (unwrappedShapes[i].Kind != shapes[i].Kind || unwrappedShapes[i].Text != shapes[i].Text || unwrappedShapes[i].Containers.Length != expected)
                        {
                            valid = false;
                            break;
                        }
                    }
                    if (valid)
                        return new ViewEditResult.Replacement(start, marker.Length, prefix, caret + separator.Length - markerLength);
                }
                return null;
            }
            int parent = first;
            int parentId = shapes[first].Containers[depth - 1].Identity;
            while (parent > 0 && shapes[parent - 1].Containers.Length >= depth && shapes[parent - 1].Containers[depth - 1].Identity == parentId) parent--;
            int parentStart = LineStart(text, ItemMarkerStart(doc, doc.Blocks[parent]));
            Match parentMarker = Regex.Match(SourceLine(text, parentStart), @"^( *)(?:[-+*]|\d{1,9}[.)])[ \t]+");
            if (!parentMarker.Success) return new ViewEditResult.Refusal(string.Empty);
            amount = oldIndent - parentMarker.Groups[1].Length;
            if (amount <= 0) return new ViewEditResult.Refusal(string.Empty);
        }
        var edited = new StringBuilder();
        int shift = 0;
        for (int pos = start; pos < end;)
        {
            int next = text.IndexOf('\n', pos); next = next < 0 || next >= end ? end : next + 1;
            string line = text[pos..next];
            bool blank = string.IsNullOrWhiteSpace(line);
            int remove = 0;
            if (!blank && backwards)
            {
                while (remove < amount && remove < line.Length && line[remove] == ' ') remove++;
                if (remove != amount) return new ViewEditResult.Refusal(string.Empty);
            }
            string prefix = !blank && !backwards ? new string(' ', amount) : string.Empty;
            string content = line[remove..];
            int markerShift = 0;
            if (pos == start && !backwards && block.Containers[^1].Kind == ContainerKind.OrderedItem
                && !(shapes[first - 1].Containers.Length > depth + 1 && shapes[first - 1].Containers[depth + 1].Kind == ContainerKind.OrderedItem))
            {
                Match number = Regex.Match(content, @"^ *\d+(?=[.)][ \t])");
                if (number.Success)
                {
                    int digits = number.Value.TrimStart(' ').Length;
                    int numberStart = number.Length - digits;
                    content = content[..numberStart] + "1" + content[number.Length..];
                    markerShift = 1 - digits;
                }
            }
            edited.Append(prefix).Append(content);
            if (pos <= caret) shift += prefix.Length - remove + markerShift;
            pos = next;
        }
        string replacement = edited.ToString();
        string candidate = text[..start] + replacement + text[end..];
        var after = BlockShape.Of(RenderDocument.Parse(candidate));
        if (after.Length != shapes.Length) return new ViewEditResult.Refusal(string.Empty);
        for (int i = 0; i < shapes.Length; i++)
        {
            int expectedDepth = shapes[i].Containers.Length + (i >= first && i <= last ? (backwards ? -1 : 1) : 0);
            if (after[i].Kind != shapes[i].Kind || after[i].Text != shapes[i].Text || after[i].Containers.Length != expectedDepth) return new ViewEditResult.Refusal(string.Empty);
        }
        return new ViewEditResult.Replacement(start, end - start, replacement, caret + shift);
    }
    private static string SourceLine(string text, int start)
    {
        int end = text.IndexOf('\n', start);
        return text[start..(end < 0 ? text.Length : end)];
    }

    private static ViewEditResult? IndentCode(RenderDocument doc, RenderBlock block, int caret, bool backwards)
    {
        string text = doc.Text;
        int fenceLine = LineStart(text, block.Start);
        if (!Regex.IsMatch(SourceLine(text, fenceLine), @"^ {0,3}(`{3,}|~{3,})")) return null;
        int line = LineStart(text, caret);
        if (line <= fenceLine) return null;
        if (!backwards) return new ViewEditResult.Replacement(caret, 0, "    ", caret + 4);
        int count = 0;
        while (count < 4 && line + count < text.Length && text[line + count] == ' ') count++;
        if (count == 0 && line < text.Length && text[line] == '\t') count = 1;
        return count == 0 ? new ViewEditResult.Refusal(string.Empty) : new ViewEditResult.Replacement(line, count, string.Empty, Math.Max(line, caret - count));
    }

}
