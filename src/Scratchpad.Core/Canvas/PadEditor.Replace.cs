using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Shared.Core;

namespace Scratchpad.Core.Canvas;

/// <summary>What a replacement in a scratchpad did.</summary>
/// <param name="Replaced">The matches that were replaced.</param>
/// <param name="Matches">The matches that were tried: the next one, or every one.</param>
/// <param name="Refusal">The reason that the first match that was left is refused, or null when none was.</param>
/// <param name="TooLarge">Whether the pad would be larger than its limit. Then nothing changed.</param>
public sealed record PadReplaceResult(int Replaced, int Matches, string? Refusal, bool TooLarge = false);

/// <summary>Replacing the matches of a search in a scratchpad.</summary>
/// <remarks>
/// A match is replaced in its source, so that the markup around it stays. A plain match, whose source is exactly what it shows, is
/// replaced by a splice of its source. The splices of a text are checked once: the new text is parsed, and what it shows must be
/// what the old text showed with the matches replaced. A match that is not plain, or that the check refuses, is replaced by the
/// planner of a paste over the match. Markup in a replacement is source, as in the AsciiDoc editor.
/// </remarks>
public sealed partial class PadEditor
{
    /// <summary>The reason a match is left when it covers only a part of the text that its source generates, such as a reference.</summary>
    public const string PartOfGenerated = "Part of a generated text can't be replaced";

    /// <summary>The reason a match is left when it is in the text of an included file, or in an include line.</summary>
    public const string IncludedText = "Text of an included file can't be replaced";

    /// <summary>The reason nothing is replaced when the search pattern timed out.</summary>
    public const string SearchTimedOut = "The search pattern timed out; nothing was replaced";

    // An include line, which the text of an included file is shown in place of.
    private static readonly Regex IncludeLine = new(@"^include::[^\n]*", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>
    /// Replaces the next match of a pattern: the first one at or after the cursor (a selected match counts), else the first one of
    /// the pad. The cursor goes into the replaced text after the replacement, or onto the block of a caption. One undo step.
    /// </summary>
    /// <param name="pattern">The pattern of the search.</param>
    /// <param name="replacement">The text that replaces the match; it is source, and no pattern.</param>
    public PadReplaceResult ReplaceNext(SearchPattern pattern, string replacement) => Replace(pattern, replacement, all: false);

    /// <summary>
    /// Replaces every match of a pattern, in the captions, texts, items and cells of all blocks, as one undo step. The cursor stays where
    /// it was, clamped to its text.
    /// </summary>
    /// <param name="pattern">The pattern of the search.</param>
    /// <param name="replacement">The text that replaces each match; it is source, and no pattern.</param>
    public PadReplaceResult ReplaceAll(SearchPattern pattern, string replacement) => Replace(pattern, replacement, all: true);

    private PadReplaceResult Replace(SearchPattern pattern, string replacement, bool all)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(replacement);

        PadSearchSpace space = SearchSpace();
        PadSearchResult found = FindMatches(pattern, space);
        if (found.TimedOut)
        {
            return new PadReplaceResult(0, 0, SearchTimedOut);
        }

        if (found.Matches.IsEmpty)
        {
            return new PadReplaceResult(0, 0, null);
        }

        IReadOnlyList<SourceRange> chosen = all ? found.Matches : [found.Matches[NextMatch(found.Matches, space)]];
        string inserted = Clean(replacement);
        string captioned = inserted.Replace('\n', ' ');
        var blocks = new Dictionary<int, PadBlock>();
        var refusals = new List<(int Space, string Reason)>();
        int replaced = 0;
        int? caret = null;
        PadSearchText? touched = null;

        foreach (IGrouping<PadSearchText, SourceRange> group in chosen.GroupBy(range => space.TextAt(range.Start)!))
        {
            PadSearchText text = group.Key;
            string old = text.Text;
            string current = old;
            if (text.Caption)
            {
                // A caption is plain text: each match is a splice, from the last to the first.
                foreach (SourceRange range in group.Reverse())
                {
                    current = string.Concat(current.AsSpan(0, range.Start - text.Start), captioned, current.AsSpan(range.End - text.Start));
                    replaced++;
                }
            }
            else
            {
                TextResult result = ReplaceInText(text, [.. group], pattern, inserted);
                current = result.Text;
                replaced += result.Replaced;
                refusals.AddRange(result.Refusals);
                caret = result.Caret;
            }

            if (current == old)
            {
                continue;
            }

            touched = text;
            PadBlock block = blocks.TryGetValue(text.Block, out PadBlock? edited) ? edited : Find(text.Block)!;
            blocks[text.Block] = text.Caption ? block with { Caption = CaptionOf(current) } : WithText(block, text.Place, current);
        }

        string? refusal = refusals.Count == 0 ? null : refusals.MinBy(refused => refused.Space).Reason;
        if (blocks.Count == 0)
        {
            return new PadReplaceResult(replaced, chosen.Count, refusal);
        }

        Pad next = Pad;
        foreach (PadBlock block in blocks.Values)
        {
            next = next.With(block);
        }

        if (Size(next) is var size && size > PadLimits.MaxBytes && size > Size(Pad))
        {
            return new PadReplaceResult(0, chosen.Count, null, TooLarge: true);
        }

        // The cursor of a caption goes onto its block, as SelectMatch puts it; a text takes the caret after the replacement.
        PadSearchText? changed = all ? null : touched;
        PadCursor target;
        if (changed is null)
        {
            target = KeptCursor(next);
        }
        else if (changed.Caption)
        {
            target = new OnBlockCursor(changed.Block, Origin(next, changed.Block));
        }
        else
        {
            string value = TextOf(next.Blocks.First(block => block.Id == changed.Block), changed.Place);
            int at = Graphemes.Snap(value, caret ?? 0);
            target = new TextCursor(changed.Block, changed.Place, at, at, null);
        }

        bool done = Command(Run.None, () =>
        {
            if (!Apply(next, target))
            {
                return false;
            }

            if (changed is { Caption: true } && Find(changed.Block) is { } block)
            {
                PadRect rect = Rect(block);
                Select(new OnBlockCursor(block.Id, rect.NearestInner(new PadPoint(rect.X + 1, rect.Y + 1))));
            }

            return true;
        });
        return done ? new PadReplaceResult(replaced, chosen.Count, refusal) : new PadReplaceResult(0, chosen.Count, EditMessages.CantEdit);
    }

    // A match of a text to replace: its offsets in the text, its offset in the space of the search, and whether its source is what it shows.
    private sealed record ReplaceTarget(int From, int To, int Space, bool Plain);

    // What a text becomes: its new source, how many matches were replaced, the refused matches, and the caret after the last replacement.
    private sealed record TextResult(string Text, int Replaced, List<(int Space, string Reason)> Refusals, int? Caret);

    /// <summary>
    /// The replacement of the matches of one text. Those that can be replaced are found first, and left alone when they are refused.
    /// The plain ones are spliced together and the result is checked once. The rest, and any plain one that the check refused, are
    /// replaced one at a time from the last to the first, each on the text that the one after it gave.
    /// </summary>
    private TextResult ReplaceInText(PadSearchText text, SourceRange[] ranges, SearchPattern pattern, string inserted)
    {
        FormattedKind kind = KindOf(text.Place);
        string old = text.Text;
        var refusals = new List<(int Space, string Reason)>();
        var includes = IncludeLine.Matches(old).Select(line => (Start: line.Index, End: line.Index + line.Length)).ToList();
        var targets = new List<ReplaceTarget>();
        ShownText before = _formatted.ShownOf(kind, old);
        foreach (SourceRange range in ranges)
        {
            int from = range.Start - text.Start;
            int to = range.End - text.Start;
            string shown = before.Part(from, to);
            bool isPlain = shown == old[from..to];
            if (includes.Any(line => from < line.End && line.Start < to))
            {
                refusals.Add((range.Start, IncludedText));
            }
            else if (!isPlain && !CoversShown(pattern, shown))
            {
                refusals.Add((range.Start, PartOfGenerated));
            }
            else
            {
                targets.Add(new ReplaceTarget(from, to, range.Start, isPlain));
            }
        }

        // A replacement with markup in it is source, as in the AsciiDoc editor: it then shows as it reads on its own.
        string read = _formatted.ShownOf(kind, inserted).Part(0, inserted.Length);
        bool Shows(string changed, string source, List<ReplaceTarget> matches)
        {
            string shown = WithoutBlanks(_formatted.ShownOf(kind, changed).Part(0, changed.Length));
            ShownText was = _formatted.ShownOf(kind, source);
            return shown == Expected(was, source.Length, matches, inserted)
                || (read != inserted && shown == Expected(was, source.Length, matches, read));
        }

        string current = old;
        int replaced = 0;
        int? caret = null;
        var plain = targets.Where(target => target.Plain).ToList();
        bool batched = false;
        if (plain.Count > 0 && Spliced(old, plain, inserted) is var spliced && Shows(spliced, old, plain))
        {
            current = spliced;
            batched = true;
            replaced += plain.Count;
            if (targets.Count == 1)
            {
                caret = plain[0].From + inserted.Length;
            }
        }

        // The matches still to replace, from the last to the first. After a batch their offsets move by what the splices changed before them.
        int Moved(int offset) => offset + plain.Where(splice => batched && splice.To <= offset).Sum(splice => inserted.Length - (splice.To - splice.From));
        var remaining = (batched ? targets.Where(target => !target.Plain) : targets).OrderByDescending(target => target.From).ToList();
        foreach (ReplaceTarget target in remaining)
        {
            int from = batched ? Moved(target.From) : target.From;
            int to = batched ? Moved(target.To) : target.To;
            if (target.Plain)
            {
                string candidate = current[..from] + inserted + current[to..];
                if (Shows(candidate, current, [new ReplaceTarget(from, to, target.Space, true)]))
                {
                    current = candidate;
                    replaced++;
                    caret = from + inserted.Length;
                    continue;
                }
            }

            AsciidocPlan plan = AsciidocEditing.Replace(_formatted.FormatSource(kind, current), from, to, inserted, null, paste: true);
            if (plan.Refusal is { } reason)
            {
                refusals.Add((target.Space, reason));
                continue;
            }

            // The planner must show what the replacement shows; a match that it changes some other way is left.
            if (!Shows(plan.Text, current, [new ReplaceTarget(from, to, target.Space, false)]))
            {
                refusals.Add((target.Space, EditMessages.CantEdit));
                continue;
            }

            current = plan.Text;
            replaced++;
            caret = plan.Caret;
        }

        return new TextResult(current, replaced, refusals, caret);
    }

    // The source of a text with each of its plain matches replaced by the text, from the first to the last.
    private static string Spliced(string old, List<ReplaceTarget> matches, string inserted)
    {
        var result = new StringBuilder(old.Length + matches.Count * inserted.Length);
        int at = 0;
        foreach (ReplaceTarget match in matches)
        {
            result.Append(old, at, match.From - at).Append(inserted);
            at = match.To;
        }

        return result.Append(old, at, old.Length - at).ToString();
    }

    // What the text shows when the matches are replaced, without its blanks: those at the ends of a line are not always shown.
    private static string Expected(ShownText was, int length, List<ReplaceTarget> matches, string inserted)
    {
        var result = new StringBuilder(length);
        int at = 0;
        foreach (ReplaceTarget match in matches)
        {
            result.Append(was.Part(at, match.From)).Append(inserted);
            at = match.To;
        }

        return WithoutBlanks(result.Append(was.Part(at, length)).ToString());
    }

    private static string WithoutBlanks(string shown) => string.Concat(shown.Where(character => !char.IsWhiteSpace(character)));

    // Whether the pattern matches all of what a source shows. A match of a part of a generated text does not, since the rest of that
    // text would go with the replacement.
    private static bool CoversShown(SearchPattern pattern, string shown) =>
        shown.Length == 0 || pattern.Matches(shown).Any(match => match.Start == 0 && match.End == shown.Length);

    /// <summary>The index of the match that a replacement of the next one goes to: the first at or after the cursor, else the first.</summary>
    private int NextMatch(ImmutableArray<SourceRange> matches, PadSearchSpace space)
    {
        int origin = Cursor is TextCursor text && space.Of(text.Block, text.Place, caption: false) is { } hit
            ? hit.Start + Math.Min(text.Offset, text.Anchor)
            : SearchCursor(space);
        for (int index = 0; index < matches.Length; index++)
        {
            if (matches[index].Start >= origin)
            {
                return index;
            }
        }

        return 0;
    }

    // The cursor after a replacement of every match: a text keeps its offsets, clamped to the text, and any other cursor stays.
    private PadCursor KeptCursor(Pad next)
    {
        if (Cursor is not TextCursor text || next.Blocks.FirstOrDefault(block => block.Id == text.Block) is not { } block)
        {
            return Cursor;
        }

        string value = TextOf(block, text.Place);
        return text with
        {
            Offset = Graphemes.Snap(value, Math.Min(text.Offset, value.Length)),
            Anchor = Graphemes.Snap(value, Math.Min(text.Anchor, value.Length)),
            Wanted = null,
            Editing = null,
        };
    }

    // A point on the block's top left corner, inside it, for a cursor that is then placed on the block.
    private static PadPoint Origin(Pad pad, int id)
    {
        PadBlock block = pad.Blocks.First(candidate => candidate.Id == id);
        return new PadPoint(block.X + 1, block.Y + 1);
    }
}
