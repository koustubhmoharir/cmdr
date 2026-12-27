using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace FormattedEditing;

/// <summary>An editor under test: a host of formatted editing that takes keys by name.</summary>
internal interface ISubject : IDisposable
{
    string Source { get; }
    int Caret { get; }
    int? Anchor { get; }

    /// <summary>Presses a key; false where the sequence ends, as where the editor opens a source field.</summary>
    bool Press(string key);

    bool Undo();
    bool Redo();

    /// <summary>What the host checks of the screen: the caret's row and that it stays where it is. Null when all is well.</summary>
    string? CheckCaret(bool replace);

    /// <summary>The blocks that are on screen.</summary>
    RenderDocument Screen { get; }
}

/// <summary>A short document with the caret, and the keys pressed in it.</summary>
internal sealed record Sequence(string Text, int Caret, string[] Keys)
{
    public override string ToString() => $"\"{Escape(Text.Insert(Caret, "¦"))}\" {string.Join(' ', Keys)}";

    public static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");
}

/// <summary>A broken invariant: at which key, and the sources with their carets around it.</summary>
internal sealed record Violation(string Rule, int Step, string Key = "", string Before = "", string After = "", string Error = "")
{
    public string Detail => Error.Length > 0 ? Error : $"{Key}: \"{Sequence.Escape(Before)}\" -> \"{Sequence.Escape(After)}\"";
}

internal static class Invariants
{
    private static readonly string[] Common =
    [
        "plain words", "", "a é e\u0301 👨‍👩‍👧 z", "one\ntwo",
    ];

    private static readonly string[] Markdown =
    [
        "**bold** end", "end **bold**", "a*b* c", "\\*not\\* it", "`code` x", "x [link](u) y", "- one\n- two", "- a\n  - b", "- [ ] task",
        "- one\n- \n- two", "1. one\n2. two", "# Title", "## A *b*", "> quoted", "| a | b |\n|---|---|\n| c | d |", "one\\\ntwo",
        "```\ncode\n```", "```", "```\ncode ", "&amp; x", "~~old~~ new",
    ];

    private static readonly string[] Asciidoc =
    [
        "*bold* end", "end _it_", "a**b** c", "\\*not* it", "`code` x", "x link:u[link] y", "* one\n* two", "* a\n** b", "* [ ] task",
        "* one\n* {empty}\n* two", ". one\n. two", "== Title", "=== A _b_", "____\nquoted\n____", "|===\n|a |b\n\n|c |d\n|===",
        "one +\ntwo", "----\ncode\n----", ":n: Al\n\nHi {n}!", "[.red]#role# x", "term:: def",
    ];

    private static readonly (string Key, int Weight)[] Keys =
    [
        ("letter", 28), ("Space", 9), ("*", 3), ("_", 2), ("`", 2), ("-", 2), ("#", 2), (".", 2), ("1", 2), ("Enter", 7),
        ("Shift+Enter", 3), ("Backspace", 10), ("Delete", 6), ("Ctrl+Backspace", 2), ("Ctrl+Delete", 2), ("Left", 5), ("Right", 5),
        ("Up", 2), ("Down", 2), ("Home", 3), ("End", 4), ("Shift+Left", 3), ("Shift+Right", 3), ("Tab", 2), ("Shift+Tab", 1),
        ("Ctrl+B", 2), ("Ctrl+I", 2), ("Paste", 2), ("PasteLines", 1),
    ];

    public const string Pasted = "p q";
    public const string PastedLines = "p\nq";

    public static Sequence Generate(int seed, bool markdown)
    {
        var random = new Random(seed);
        string[] fragments = [.. Common, .. markdown ? Markdown : Asciidoc];
        var text = new StringBuilder(fragments[random.Next(fragments.Length)]);
        for (int more = random.Next(3); more > 0; more--)
            text.Append(random.Next(6) == 0 ? "\n" : "\n\n").Append(fragments[random.Next(fragments.Length)]);
        string source = random.Next(4) == 0 ? text.ToString().Replace("\n", "\r\n") : text.ToString();

        int[] places = [.. StringInfo.ParseCombiningCharacters(source).Append(source.Length)];
        int caret = places[random.Next(places.Length)];

        var keys = new List<string>();
        int total = Keys.Sum(k => k.Weight), count = random.Next(4, 11);
        while (keys.Count < count)
        {
            int pick = random.Next(total);
            string key = Keys.First(k => (pick -= k.Weight) < 0).Key;
            if (key != "letter") { keys.Add(key); continue; }
            keys.Add("qxz"[random.Next(3)].ToString());
            if (random.Next(3) == 0 && keys.Count < count) keys.Add("Backspace");
        }
        return new(source, caret, [.. keys]);
    }

    // What a block shows: its text, a line for each source line, and the style of each character that is not a space.
    private sealed record Shown(string Kind, string Text, string Styles, int Start, int End, int[] Offsets);

    private static Shown[] Visible(RenderDocument document) => [.. document.Blocks.Select(block =>
    {
        var cells = block.Runs.Select(run => run.Cells.Where(c => c.IsMapped && c.Style.Role != StyleRole.TaskBox).ToArray()).ToArray();
        string text = string.Join('\n', cells.Select(line => string.Concat(line.Select(c => c.Text))));
        string styles = string.Concat(cells.SelectMany(line => line).Where(c => c.Text != " ").Select(c => $"{(int)c.Style.Inline},"));
        // A line break counts from just after the last character of the line before it, or else from after the break before.
        // An empty table cell has no character: the break after it counts from the cell's place.
        int[] places = block.Table is { } table ? [.. table.Rows.SelectMany(row => row.Positions.IsDefault ? [] : row.Positions)] : [];
        var offsets = new List<int>();
        for (int index = 0; index < cells.Length; index++)
        {
            if (index > 0) offsets.Add(index <= places.Length && cells[index - 1].Length == 0 && places[index - 1] >= 0
                ? block.Start + places[index - 1] : offsets.Count > 0 ? offsets[^1] + 1 : block.Start);
            offsets.AddRange(cells[index].SelectMany(c => Enumerable.Repeat(block.Start + c.Offset, c.Text.Length)));
        }
        string kind = $"{block.Kind}{block.HeadingLevel}/{string.Join('/', block.Containers.Select(c => c.Kind))}";
        return new Shown(kind, text, styles, block.Start, block.End, [.. offsets]);
    })];

    public static RenderDocument Parse(string source, bool markdown) => EditableWhitespace.Project(
        markdown ? RenderDocument.Parse(source) : AsciidocSyntax.Instance.Parse(source), markdown: markdown);

    private sealed record State(string Source, int Caret, int? Anchor, Shown[] Blocks)
    {
        public bool Selection => Anchor is int anchor && anchor != Caret;

        // The block the caret is in, or -1, and the number of characters it shows before the caret.
        public int Block => Array.FindIndex(Blocks, b => b.Start <= Caret && Caret <= b.End);
        public int Position => Block < 0 ? 0 : Blocks[Block].Offsets.Count(offset => offset < Caret);

        // Spaces that start a line of source are not shown until text comes before them.
        public bool IndentedLine => Source.AsSpan(Caret == 0 ? 0 : Source.LastIndexOf('\n', Caret - 1) + 1) is [' ', ..];

        // The block the caret is in, or else the number of blocks before it.
        public int At => Block >= 0 ? Block : Blocks.Count(b => b.End < Caret);
    }

    private static State Take(ISubject subject, bool markdown) =>
        new(subject.Source, subject.Caret, subject.Anchor, Visible(Parse(subject.Source, markdown)));

    /// <summary>Runs a sequence and returns what it breaks first, or null.</summary>
    public static Violation? Run(Sequence sequence, ISubject subject, bool markdown)
    {
        var history = new List<(string Source, int Caret, int? Anchor)>();
        int step = 0;
        try
        {
            State before = Take(subject, markdown);
            string original = before.Source;
            (State State, int Step)? typed = null, broke = null;
            // A space the source cannot hold yet, as at the end of a table cell, comes with the next letter.
            bool pending = false;
            for (; step < sequence.Keys.Length; step++)
            {
                string key = sequence.Keys[step];
                history.Add((before.Source, before.Caret, before.Anchor));
                if (!subject.Press(key)) break;
                State after = Take(subject, markdown);
                bool edited = after.Source != before.Source;
                bool held = pending && IsLetter(key);
                pending = !edited && key == "Space";
                if (edited && !held && Check(before, key, after) is { } broken) return Broken(broken, step, key, before, after);
                // A marker alone on its line is read as one only with the letter, so the Backspace finds an item to empty.
                if (key == "Backspace" && typed is { } letter && letter.Step == step - 1 && !before.Selection &&
                    !BareMarker.IsMatch(LineBefore(letter.State)) && Restored(letter.State, after) is { } unequal)
                    return Broken(unequal, step, key, letter.State, after);
                if (key == "Backspace" && broke is { } split && split.Step == step - 1 && !before.Selection &&
                    !Same(split.State.Blocks, after.Blocks))
                    return Broken("g: Backspace does not reverse the line break", step, key, split.State, after);
                broke = edited && key is "Enter" or "Shift+Enter" && !before.Selection ? (before, step) : null;
                typed = edited && !held && IsLetter(key) && !before.Selection ? (before, step) : null;
                if (subject.CheckCaret(replace: false) is { } caret) return Broken(caret, step, key, before, after);
                if (!Same(Visible(subject.Screen), after.Blocks))
                    return Broken("f: the screen differs from the reread source", step, key, before, after);
                before = after;
            }

            if (subject.CheckCaret(replace: true) is { } moved) return Broken(moved, step - 1, "", before, before);
            return Undone(subject, history, original);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            string at = e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(" in ", StringComparison.Ordinal) && l.Contains("edit", StringComparison.OrdinalIgnoreCase))?.Trim() ?? "";
            return new($"f: {e.GetType().Name} {at[(at.LastIndexOf('/') + 1)..]}", Math.Min(step, sequence.Keys.Length - 1), Error: e.ToString());
        }
    }

    // Every undone state is one that a key was pressed in, the original source comes back and Redo makes the edits again.
    private static Violation? Undone(ISubject subject, List<(string Source, int Caret, int? Anchor)> history, string original)
    {
        var end = (subject.Source, subject.Caret, subject.Anchor);
        var states = new List<(string Source, int Caret, int? Anchor)>();
        for (int guard = 0; guard < 60 && subject.Undo(); guard++)
        {
            var state = (subject.Source, subject.Caret, subject.Anchor);
            states.Add(state);
            // Recognizing typed syntax is a step of its own: the state between holds the typed characters.
            if (!history.Contains(state) && !history.Any(h => IsLiteralStep(Unselected(h.Source, h.Caret, h.Anchor), state.Source)))
                return new("c: Undo reaches a state that no key was pressed in", history.Count - 1, After: state.Source.Insert(state.Caret, "¦"));
        }
        if (subject.Source != original) return new("c: undoing everything does not give the original source", history.Count - 1, Before: original, After: subject.Source);
        while (subject.Redo()) { }
        return states.Count == 0 || subject.Source == end.Source ? null
            : new("c: Redo does not give the edited source", history.Count - 1, Before: end.Source, After: subject.Source);
    }

    // What is typed over a selection takes its place.
    private static string Unselected(string source, int caret, int? anchor) =>
        anchor is int other ? source.Remove(Math.Min(caret, other), Math.Abs(caret - other)) : source;

    // One character more, whatever escapes it takes.
    private static bool IsLiteralStep(string before, string state)
    {
        (before, state) = (before.Replace("\\", ""), state.Replace("\\", ""));
        int added = state.Length - before.Length, head = 0;
        while (head < before.Length && head < state.Length && before[head] == state[head]) head++;
        return added == 1 && before.AsSpan(head).SequenceEqual(state.AsSpan(head + added));
    }

    public static bool IsLetter(string key) => key.Length == 1 && char.IsLetter(key[0]);

    private static string Words(IEnumerable<Shown> blocks) => string.Concat(blocks.SelectMany(b => b.Text).Where(c => !char.IsWhiteSpace(c)));

    private static string Trimmed(string text) => string.Join('\n', text.Split('\n').Select(line => line.TrimEnd(' ')));

    private static bool Same(Shown[] one, Shown[] other) =>
        one.Where(b => b.Text.Length > 0).Select(b => (b.Kind, Trimmed(b.Text).TrimStart(' '), b.Styles))
            .SequenceEqual(other.Where(b => b.Text.Length > 0).Select(b => (b.Kind, Trimmed(b.Text).TrimStart(' '), b.Styles)));

    private static string? Restored(State before, State after) =>
        Same(before.Blocks, after.Blocks) ? null : "b: a letter and Backspace do not restore what is shown";

    private static string? Check(State before, string key, State after)
    {
        if (IsAttributeEntry(before) || IsAttributeEntry(after)) return null;
        // A marker alone on its line is read as one with the first letter after it, and a letter with a . at a space.
        if (IsLetter(key) && BareMarker.IsMatch(LineBefore(before)) || key == "Space" && LetteredMarker.IsMatch(LineBefore(before))) return null;
        if (IsLetter(key) && !before.Selection) return Letter(before, key, after);
        if (key is "Space" or "Enter" or "Shift+Enter" or "Backspace" or "Delete" or "Ctrl+Backspace" or "Ctrl+Delete")
            return Kept(before, key, after);
        return null;
    }

    private static readonly Regex BareMarker = new(@"^(\*+|\.+|-|=+|#+|[0-9]+\.|[A-Za-z]\.) +$");

    private static readonly Regex LetteredMarker = new(@"^[A-Za-z]\.$");

    private static string LineBefore(State state) =>
        state.Source[(state.Caret == 0 ? 0 : state.Source.LastIndexOf('\n', state.Caret - 1) + 1)..state.Caret];

    // An attribute entry shows nothing, so what is typed in one is not seen.
    private static bool IsAttributeEntry(State state)
    {
        int start = state.Caret == 0 ? 0 : state.Source.LastIndexOf('\n', state.Caret - 1) + 1;
        return start < state.Source.Length && state.Source[start] == ':';
    }

    private static string? Letter(State before, string letter, State after)
    {
        // a) is about typing in text. Elsewhere the letter may start a block, and nothing else changes.
        if (before.Block < 0 || before.Blocks[before.Block].Kind.StartsWith("ThematicBreak", StringComparison.Ordinal))
            return Words(after.Blocks).Length >= Words(before.Blocks).Length + 1 ? null : "a: a letter between blocks is not shown";
        if (before.Blocks.Length != after.Blocks.Length) return "a: a letter changes the number of blocks";
        for (int i = 0; i < before.Blocks.Length; i++)
        {
            if (before.Blocks[i].Kind != after.Blocks[i].Kind) return "a: a letter changes a block's kind";
            if (i != before.Block && Trimmed(before.Blocks[i].Text) != Trimmed(after.Blocks[i].Text)) return "a: a letter changes another block";
        }
        string old = before.Blocks[before.Block].Text;
        int at = before.Position;
        // Typing at the end of a format goes on with it. A caret just past the marks that close one is at the end of its
        // text, also where that ends a line of the block, such as a table cell.
        if (at > 0 && at <= old.Length && old[at - 1] == '\n' && before.Source[..before.Caret] is [.., '*' or '_' or '`' or '#' or '~']) at--;
        Func<string, string> compared = before.IndentedLine ? text => text.Replace(" ", "") : Trimmed;
        if (compared(after.Blocks[before.Block].Text) != compared(old.Insert(at, letter))) return "a: the block does not gain just the letter at the caret";
        return after.Block == before.Block && (after.Position == at + 1 || before.IndentedLine) ? null : "a: the caret is not after the letter";
    }

    private static string? Kept(State before, string key, State after)
    {
        string old = Words(before.Blocks), now = Words(after.Blocks);
        bool removes = key is not ("Space" or "Enter" or "Shift+Enter") || before.Selection;
        if (old != now && !(removes && Removed(old, now, one: !before.Selection && key is "Backspace" or "Delete")) && !IsRecognized(key, old, now))
            return $"d: {key} loses or changes visible characters";

        // Only the caret's block and the one it joins or splits change. A selection can reach further.
        if (before.Selection) return null;
        int at = before.At;
        bool backward = key is "Backspace" or "Ctrl+Backspace";
        int first = backward || before.Block < 0 ? at - 1 : at;
        int last = key is "Delete" or "Ctrl+Delete" || before.Block < 0 ? at + 1 : at;
        string[] x = [.. before.Blocks.Select(b => Trimmed(b.Text))], y = [.. after.Blocks.Select(b => Trimmed(b.Text))];
        int head = 0;
        while (head < x.Length && head < y.Length && x[head] == y[head]) head++;
        int tail = 0;
        while (tail < x.Length && tail < y.Length && x[^(tail + 1)] == y[^(tail + 1)]) tail++;
        return head >= Math.Min(first, x.Length) && tail >= x.Length - 1 - last ? null : $"d: {key} changes another block";
    }

    private static bool Removed(string old, string now, bool one)
    {
        if (now.Length >= old.Length) return false;
        int head = 0;
        while (head < now.Length && old[head] == now[head]) head++;
        int length = old.Length - now.Length;
        if (!old.AsSpan(head + length).SequenceEqual(now.AsSpan(head))) return false;
        // One key takes one character; an attribute reference or a link with no text left goes whole.
        return !one || new StringInfo(old.Substring(head, length)).LengthInTextElements == 1 || length == 2;
    }

    // A space or a mark can complete typed syntax, whose markers are then no longer shown.
    private static bool IsRecognized(string key, string old, string now)
    {
        if (key != "Space") return false;
        int matched = 0;
        foreach (char c in old)
        {
            if (matched < now.Length && now[matched] == c) matched++;
            else if (!"*_`#-+.>~[]0123456789=|".Contains(c)) return false;
        }
        return matched == now.Length;
    }

    private static Violation Broken(string rule, int step, string key, State before, State after) =>
        new(rule, step, key, before.Source.Insert(before.Caret, "¦"), after.Source.Insert(after.Caret, "¦"));

    // The line the caret is on before the key that breaks a rule, with the caret and without it.
    private static bool OnLine(Violation violation, string pattern) => Lines(violation.Before, 0) is { } line
        && (Regex.IsMatch(line, pattern) || Regex.IsMatch(line.Replace("¦", ""), pattern));

    // The lines of the caret's block: those around it up to a blank line, with some more above or below.
    private static bool InBlock(Violation violation, string pattern) => Regex.IsMatch(Lines(violation.Before, 1000)?.Replace("¦", "") ?? "", pattern);

    // The caret's line in a source with its caret, and up to some lines of the block on each side.
    private static string? Lines(string source, int around)
    {
        string[] lines = source.Replace("\r", "").Split('\n');
        int at = Array.FindIndex(lines, line => line.Contains('¦'));
        if (at < 0) return null;
        int from = at, to = at;
        while (from > 0 && at - from < around && lines[from - 1].Length > 0) from--;
        while (to + 1 < lines.Length && to - at < around && lines[to + 1].Length > 0) to++;
        return string.Join('\n', lines[from..(to + 1)]);
    }

    private static bool Text(Violation violation) => violation.Rule[0] is 'a' or 'd';

    /// <summary>What is out of scope, each as narrow as the invariants can tell it.</summary>
    private static readonly (string Name, Func<Sequence, Violation, bool> Holds)[] Known =
    [
        // Notes indent on purpose, so spaces that start a line can make it a literal block.
        ("a space typed at the start of a note's line makes it a literal block",
            (s, v) => Text(v) && s.Keys[v.Step] == "Space" && OnLine(v, @"^(\[[^\]]*\])?[*_#`]*¦")),
        ("a space that starts a line is not on the caret's row",
            (_, v) => v.Rule[0] == 'e' && Lines(v.After, 0) is { } line && (line.StartsWith("¦ ", StringComparison.Ordinal) || line.StartsWith(' '))),
        ("an edit on a line that starts with a space, or leaves it starting with one, reads a literal block as text or back",
            (_, v) => Text(v) && (OnLine(v, @"^ ") || Lines(v.After, 0) is { } line && line.Replace("¦", "").StartsWith(' '))),
        ("description lists", (_, v) => v.Rule[0] is 'a' or 'd' or 'e' && InBlock(v, "::")),
        ("an edit breaks a link's target apart", (_, v) => Text(v) && OnLine(v, @"link:|\]\(")),
        ("block titles: a . and no space after it at the start of a line of the caret's block",
            (_, v) => v.Rule[0] is 'a' or 'd' && InBlock(v, @"(^|\n)\.([^ .\n]|$|\n)")),
        // AsciiDoc drops a line's trailing blanks, so a + before them ends its line too.
        ("a + typed by hand that ends a line turns into text or back", (_, v) => Text(v) && InBlock(v, @" \+ *(\n|$)")),

        // Deleting the break before a description term joins it to the text, and its :: goes with the break, as a marker does.
        ("deleting the break before a description term", (_, v) =>
            v.Rule[0] == 'd' && v.Key is "Delete" or "Ctrl+Delete" &&
            v.After.Replace("¦", "") == Regex.Replace(v.Before.Replace("¦", ""), @"\n\n([^\n]*[^:\n])::", "\n$1")),

        // An empty line ends an indented literal paragraph, so what follows it reads as prose.
        ("a line break in an indented literal paragraph", (s, v) =>
            v.Rule[0] == 'd' && s.Keys[v.Step] is "Enter" or "Shift+Enter" && InBlock(v, @"(^|\n) +\S")),

        // Listings and cells show these: the invariant does not count a space or break that ends it until a letter follows.
        ("a letter after a space or line break that ends a listing or a table cell",
            (s, v) => v.Rule[0] == 'a' && IsLetter(s.Keys[v.Step]) && OnLine(v, @" ¦( *\||$)|^¦$") && InBlock(v, @"(^|\n)(----|\|===)")),

        // A line break before marks that close a format shows once text follows it.
        ("a letter after a line break that only closing marks follow",
            (s, v) => v.Rule[0] == 'a' && IsLetter(s.Keys[v.Step]) && OnLine(v, @"^¦(__|\*\*|``|##)$")),

        // Typing replaces {empty}: the invariant does not count the line break or blanks that it held open before.
        ("a letter that replaces a {empty} holding a line or blanks",
            (s, v) => v.Rule[0] == 'a' && IsLetter(s.Keys[v.Step]) && OnLine(v, @"\{empty\} *¦( |$)") && InBlock(v, @"\{empty\}[\n ]")),
    ];

    /// <summary>
    /// Runs seeded sequences and returns a report of what breaks, grouped by rule, each with its shortest example. It is empty
    /// where nothing changed: exceptions, by the predicates, and the sequences listed in KnownFailures.txt are left out.
    /// See the README for the longer run (INVARIANTS_COUNT) and for the hunt for defects (INVARIANTS_SEED, INVARIANTS_LOG).
    /// </summary>
    public static string Explore(int seed, int count, bool markdown, Func<Sequence, ISubject> open)
    {
        count *= int.TryParse(Environment.GetEnvironmentVariable("INVARIANTS_COUNT"), out int times) ? times : 1;
        seed += int.TryParse(Environment.GetEnvironmentVariable("INVARIANTS_SEED"), out int offset) ? offset : 0;
        string? log = Environment.GetEnvironmentVariable("INVARIANTS_LOG");
        // Other seeds find defects that were there before, so they are written down and fail nothing.
        bool hunt = offset != 0;
        if (hunt && log is null) return "INVARIANTS_SEED hunts for defects and needs INVARIANTS_LOG, the folder to write them to.";
        string host = $"{(markdown ? "md" : "adoc")} {open.Method.DeclaringType!.Assembly.GetName().Name}: ";
        HashSet<string> listed = [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "KnownFailures.txt"))
            .Where(line => line.StartsWith(host, StringComparison.Ordinal))];
        var unlisted = new List<string>();
        var mended = new List<string>();

        Violation? Try(Sequence sequence)
        {
            try
            {
                using ISubject subject = open(sequence);
                return Run(sequence, subject, markdown);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return new("f: opening the document throws " + e.GetType().Name, 0, Error: e.ToString());
            }
        }

        var found = new Dictionary<(string Rule, string Key, string Shape), (int Count, Sequence Sequence, Violation Violation)>();
        var skipped = new Dictionary<string, int>();
        for (int i = 0; i < count; i++)
        {
            Sequence sequence = Generate(seed + i, markdown);
            string line = host + sequence;
            if (Try(sequence) is not { } violation)
            {
                if (listed.Contains(line)) mended.Add(line);
                continue;
            }
            if (listed.Contains(line)) continue;
            if (Known.FirstOrDefault(k => k.Holds(sequence, violation)) is { Name: { } name })
            {
                skipped[name] = skipped.GetValueOrDefault(name) + 1;
                continue;
            }
            unlisted.Add(line);
            Sequence cut = sequence with { Keys = sequence.Keys[..Math.Clamp(violation.Step + 1, 1, sequence.Keys.Length)] };
            // Violations with the same rule, key and shape of the caret's line are likely to have the same cause.
            var cause = (violation.Rule, violation.Key, Shape(violation.Before));
            if (!found.TryGetValue(cause, out var entry)) found[cause] = (1, cut, violation);
            else found[cause] = cut.ToString().Length < entry.Sequence.ToString().Length
                ? (entry.Count + 1, cut, violation) : (entry.Count + 1, entry.Sequence, entry.Violation);
        }

        var report = new StringBuilder();
        foreach (var ((rule, key, shape), entry) in found.OrderByDescending(e => e.Value.Count).ThenBy(e => e.Key.Rule, StringComparer.Ordinal))
        {
            var (small, violation) = log is null ? (entry.Sequence, entry.Violation) : Smallest(entry.Sequence, entry.Violation, Try);
            report.AppendLine(CultureInfo.InvariantCulture, $"[{entry.Count}x] {rule} | {key} | {shape}\n  {small}\n  {violation.Detail}");
            if (log is not null) report.AppendLine(CultureInfo.InvariantCulture, $"  from {entry.Sequence}");
        }
        if (log is not null)
        {
            Directory.CreateDirectory(log);
            File.WriteAllText(Path.Combine(log, $"{(markdown ? "md" : "adoc")}-{open.Method.DeclaringType!.Assembly.GetName().Name}-{seed}.log"),
                $"{count} sequences; known: {string.Join(", ", skipped.Select(s => $"{s.Key}={s.Value}"))}\n{report}\nSequences:\n{string.Join('\n', unlisted)}\n");
        }
        if (hunt) return "";
        if (report.Length > 0)
            report.Insert(0, "These sequences passed before: failures that were there already are listed in KnownFailures.txt.\n");
        if (mended.Count > 0)
            report.AppendLine(CultureInfo.InvariantCulture, $"These pass now. Delete their lines from tests/FormattedEditing/KnownFailures.txt:\n{string.Join('\n', mended)}");
        return report.ToString();
    }

    // The caret's line with every letter written as a, every digit as 1 and each run of a character as one.
    private static string Shape(string source)
    {
        string line = Lines(source, 0) ?? "";
        line = Regex.Replace(Regex.Replace(line, @"\p{L}\p{M}*", "a"), @"\d", "1");
        return Regex.Replace(line, @"(.)\1+", "$1");
    }

    // Drops keys and then characters of the document while the same rule stays broken.
    private static (Sequence, Violation) Smallest(Sequence sequence, Violation violation, Func<Sequence, Violation?> run)
    {
        int budget = 300;
        bool Takes(Sequence candidate)
        {
            // The same cause, as far as the grouping tells, and none of those that are out of scope.
            if (budget-- <= 0 || run(candidate) is not { } found || found.Rule != violation.Rule || found.Key != violation.Key ||
                Shape(found.Before) != Shape(violation.Before) || Known.Any(k => k.Holds(candidate, found))) return false;
            (sequence, violation) = (candidate, found);
            return true;
        }

        for (int key = sequence.Keys.Length - 1; key >= 0 && sequence.Keys.Length > 1; key--)
            if (key < sequence.Keys.Length) Takes(sequence with { Keys = [.. sequence.Keys.Where((_, i) => i != key)] });
        for (int size = 8; size >= 1; size /= 2)
        {
            for (int at = sequence.Text.Length - size; at >= 0; at--)
            {
                if (at + size > sequence.Text.Length) continue;
                string text = sequence.Text.Remove(at, size);
                // Not half a line end either.
                if (text.Where((c, i) => c == '\r' && (i + 1 == text.Length || text[i + 1] != '\n')).Any()) continue;
                int caret = sequence.Caret >= at + size ? sequence.Caret - size : Math.Min(sequence.Caret, at);
                if (text.Where((c, i) => char.IsSurrogate(c) && !(i + 1 < text.Length && char.IsSurrogatePair(c, text[i + 1])
                    || i > 0 && char.IsSurrogatePair(text[i - 1], c))).Any()) continue;
                Takes(sequence with { Text = text, Caret = caret });
            }
        }
        return (sequence, violation);
    }
}
