using System.Diagnostics.CodeAnalysis;

namespace Shared.Core;

/// <summary>
/// The result of a fuzzy match: the score, and the positions in the candidate that the best alignment of the words uses.
/// </summary>
/// <param name="Score">The sum of the words' scores, with termex's name bonus. A higher score ranks first.</param>
/// <param name="Positions">The indexes of the matched characters in the candidate, sorted and distinct, for highlighting.</param>
public sealed record FuzzyResult(int Score, IReadOnlyList<int> Positions);

/// <summary>
/// Matches a <see cref="FuzzyQuery"/> against a candidate path, as fzf does: every word must match the candidate as a subsequence, and the
/// best-scoring alignment of each word decides its score. The scores and bonuses follow fzf's algorithm v2 (fzf 0.44, <c>src/algo/algo.go</c>),
/// with the differences that are named on the constants.
/// </summary>
/// <remarks>
/// <para>
/// A word matches when its characters appear in the candidate in order, not necessarily next to each other. A word is scored by a dynamic
/// program over the candidate: each matched character earns a score for its position, a run of consecutive matches earns a bonus, and each
/// skipped character costs a gap penalty. The best alignment is the one with the highest score, not the first one found, so a word that appears
/// as a whole somewhere else beats a scattered match that starts earlier.
/// </para>
/// <para>
/// The positions are the ones of the best alignment, so they can be highlighted. The total score is the sum over the words.
/// </para>
/// <para>
/// Termex adds one rule that fzf does not have: when a word's first matched character is in the file name, the word earns its length times
/// <see cref="NameBonusPerCharacter"/>. This makes <c>abc</c> prefer <c>x/abc.txt</c> to <c>a/b/c.txt</c> even where fzf would not.
/// </para>
/// <para>
/// Smart case: a word with an upper-case letter matches only the same case. A word without one ignores case.
/// </para>
/// <para>
/// Long candidates use fzf's algorithm v1 instead, a greedy scan: the first match from the left, tightened from the right. It is used when the
/// candidate is longer than <see cref="MaxDynamicLength"/> characters or the table of the dynamic program would have more than
/// <see cref="MaxDynamicCells"/> cells. Its score is the score of the alignment it finds, so the ranking is the same kind, though it may not be the best
/// alignment.
/// </para>
/// <para>
/// Thread safety: the methods are static and keep their working tables per thread, so they may be called from several threads at once. A
/// <see cref="FuzzyQuery"/> is immutable and can be shared. The tables are reused, so a thread's first call with a long candidate allocates and
/// later calls do not.
/// </para>
/// </remarks>
public static class FuzzyMatch
{
    /// <summary>The score of a matched character, before its bonus. fzf's <c>scoreMatch</c>.</summary>
    private const int ScoreMatch = 16;

    /// <summary>The penalty for the first skipped character between two matches. fzf's <c>scoreGapStart</c>.</summary>
    private const int ScoreGapStart = -3;

    /// <summary>The penalty for each further skipped character between two matches. fzf's <c>scoreGapExtension</c>.</summary>
    private const int ScoreGapExtension = -1;

    /// <summary>The bonus for a match that starts a word, after a non-word character other than white space and <c>/</c>. fzf's <c>bonusBoundary</c>.</summary>
    private const int BonusBoundary = ScoreMatch / 2;

    /// <summary>
    /// The bonus for a match that starts a segment after a <c>/</c>. fzf's path mode gives a delimiter 9 (<c>bonusBoundaryDelimiter</c>), and this
    /// matcher uses that value for <c>/</c> only.
    /// </summary>
    private const int BonusPathSegment = 9;

    /// <summary>
    /// The bonus for the first character of the candidate. It is fzf's <c>bonusBoundaryWhite</c>, which is <c>bonusBoundary + 2</c>: fzf treats the
    /// start of the input as a boundary after white space.
    /// </summary>
    private const int BonusBoundaryWhite = BonusBoundary + 2;

    /// <summary>The bonus for a non-word character. fzf's <c>bonusNonWord</c>.</summary>
    private const int BonusNonWord = ScoreMatch / 2;

    /// <summary>The bonus for the first letter of a camelCase hump, or of a digit run after a letter. fzf's <c>bonusCamel123</c>.</summary>
    private const int BonusCamel = BonusBoundary + ScoreGapExtension;

    /// <summary>
    /// The least bonus of a match that continues a run. fzf's <c>bonusConsecutive</c>. A run also keeps the largest boundary bonus that it has seen
    /// (fzf's <c>firstBonus</c>), and each character of the run is scored with the larger of that and this value.
    /// </summary>
    private const int BonusConsecutive = -(ScoreGapStart + ScoreGapExtension);

    /// <summary>The bonus of the first word character is multiplied by this. fzf's <c>bonusFirstCharMultiplier</c>.</summary>
    private const int BonusFirstCharMultiplier = 2;

    /// <summary>The points per character that a word earns when its match is in the file name. This is termex's own rule.</summary>
    public const int NameBonusPerCharacter = 4;

    /// <summary>The longest candidate that the dynamic program scores. Longer candidates use the greedy scan.</summary>
    public const int MaxDynamicLength = 1024;

    /// <summary>The most cells of the dynamic program's table for one word. Larger ones use the greedy scan.</summary>
    public const int MaxDynamicCells = 1 << 16;

    /// <summary>The value of a cell that cannot be reached.</summary>
    private const int NoScore = int.MinValue / 2;

    /// <summary>A cell of the table whose best score comes from the match at that cell, not from a skip.</summary>
    private const byte FromMatch = 1;

    /// <summary>A match cell that continues the run at the previous character and the previous word character.</summary>
    private const byte Consecutive = 2;

    [ThreadStatic]
    private static Buffers? _buffers;

    /// <summary>
    /// Matches <paramref name="query"/> against <paramref name="candidate"/>, and gives the score and the positions of the best alignment.
    /// </summary>
    /// <param name="query">The parsed query. An empty query matches nothing.</param>
    /// <param name="candidate">The path relative to the search folder, with <c>/</c> as the separator.</param>
    /// <param name="nameStart">The index in <paramref name="candidate"/> where the file name starts. It is the length of the candidate's folder part.</param>
    /// <param name="result">The score and positions when the query matches; <c>null</c> otherwise.</param>
    /// <returns><c>true</c> when every word matches the candidate.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> or <paramref name="candidate"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nameStart"/> is negative or after the end of the candidate.</exception>
    public static bool TryMatch(FuzzyQuery query, string candidate, int nameStart, [NotNullWhen(true)] out FuzzyResult? result)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentOutOfRangeException.ThrowIfNegative(nameStart);
        if (nameStart > candidate.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(nameStart), "The name starts after the end of the candidate.");
        }

        result = null;
        if (query.IsEmpty || candidate.Length == 0)
        {
            return false;
        }

        Buffers buffers = _buffers ??= new Buffers();
        buffers.EnsureBonus(candidate.Length);
        FillBonuses(candidate, buffers.Bonus);

        buffers.Found.Clear();
        int total = 0;
        foreach (FuzzyWord word in query.Words)
        {
            if (!TryMatchWord(word, candidate, nameStart, buffers, out int wordScore))
            {
                return false;
            }

            total += wordScore;
        }

        buffers.Found.Sort();
        var positions = new List<int>(buffers.Found.Count);
        foreach (int position in buffers.Found)
        {
            if (positions.Count == 0 || positions[^1] != position)
            {
                positions.Add(position);
            }
        }

        result = new FuzzyResult(total, positions);
        return true;
    }

    /// <summary>The same as <see cref="TryMatch(FuzzyQuery, string, int, out FuzzyResult?)"/>, for a query that is not parsed yet.</summary>
    /// <param name="query">The text typed in the search box. It is parsed on each call, so prefer a parsed <see cref="FuzzyQuery"/> for many candidates.</param>
    /// <param name="candidate">The path relative to the search folder, with <c>/</c> as the separator.</param>
    /// <param name="nameStart">The index in <paramref name="candidate"/> where the file name starts.</param>
    /// <param name="result">The score and positions when the query matches; <c>null</c> otherwise.</param>
    /// <returns><c>true</c> when every word matches the candidate.</returns>
    public static bool TryMatch(string query, string candidate, int nameStart, [NotNullWhen(true)] out FuzzyResult? result)
    {
        ArgumentNullException.ThrowIfNull(query);
        return TryMatch(FuzzyQuery.Parse(query), candidate, nameStart, out result);
    }

    /// <summary>Gives every character of the candidate the bonus for a match there, which depends on the character before it.</summary>
    private static void FillBonuses(string text, int[] bonus)
    {
        for (int i = 0; i < text.Length; i++)
        {
            bonus[i] = BonusAt(text, i);
        }
    }

    /// <summary>
    /// The bonus for a match at <paramref name="i"/>. A letter or digit that follows a separator is a word start. A camelCase hump or the first digit
    /// after letters is a bonus of its own. Other non-word characters earn a flat bonus.
    /// </summary>
    private static int BonusAt(string text, int i)
    {
        char current = text[i];
        if (!char.IsLetterOrDigit(current))
        {
            return BonusNonWord;
        }

        if (i == 0)
        {
            return BonusBoundaryWhite;
        }

        char previous = text[i - 1];
        if (!char.IsLetterOrDigit(previous))
        {
            // As fzf: after whitespace the boundary bonus is bonusBoundaryWhite, after a path separator its delimiter bonus, after another non-word
            // character the plain boundary bonus.
            return previous == '/' ? BonusPathSegment : char.IsWhiteSpace(previous) ? BonusBoundaryWhite : BonusBoundary;
        }

        if (char.IsLower(previous) && char.IsUpper(current))
        {
            return BonusCamel;
        }

        if (!char.IsDigit(previous) && char.IsDigit(current))
        {
            return BonusCamel;
        }

        return 0;
    }

    /// <summary>
    /// Matches one word. Its positions go into <see cref="Buffers.Found"/>, and its score, with the name bonus, is in <paramref name="score"/>.
    /// </summary>
    private static bool TryMatchWord(FuzzyWord word, string candidate, int nameStart, Buffers buffers, out int score)
    {
        int length = word.Text.Length;
        bool aligned = candidate.Length <= MaxDynamicLength && candidate.Length * length <= MaxDynamicCells
            ? AlignDynamic(word, candidate, buffers, out score)
            : AlignGreedy(word, candidate, buffers, out score);
        if (!aligned)
        {
            return false;
        }

        int[] positions = buffers.Positions;
        if (positions[0] >= nameStart)
        {
            score += length * NameBonusPerCharacter;
        }

        for (int j = 0; j < length; j++)
        {
            buffers.Found.Add(positions[j]);
        }

        return true;
    }

    /// <summary>
    /// fzf's algorithm v2 for one word: the best alignment by dynamic programming. <c>cost[i, j]</c> is the best score of the word's first
    /// <c>j + 1</c> characters, with the last of them at <c>i</c>. <c>best[i, j]</c> is the best score of the same characters, at or before
    /// <c>i</c>. A skipped character costs <see cref="ScoreGapStart"/> after a match and <see cref="ScoreGapExtension"/> after a skip.
    /// </summary>
    private static bool AlignDynamic(FuzzyWord word, string text, Buffers buffers, out int score)
    {
        int n = text.Length;
        int m = word.Text.Length;
        buffers.EnsureTable(n, m);
        int[] bonus = buffers.Bonus;
        int[] cost = buffers.Cost;
        int[] best = buffers.Best;
        int[] runs = buffers.Runs;
        byte[] flags = buffers.Flags;

        for (int i = 0; i < n; i++)
        {
            int row = i * m;
            int previousRow = row - m;
            for (int j = 0; j < m; j++)
            {
                int matched = NoScore;
                int run = 0;
                byte flag = 0;
                if (SameCharacter(text[i], word, j))
                {
                    if (j == 0)
                    {
                        matched = ScoreMatch + (bonus[i] * BonusFirstCharMultiplier);
                        run = bonus[i];
                    }
                    else if (i > 0)
                    {
                        // After the previous word character at an earlier index, or at the one just before. A run continues only at the one just before.
                        int afterSkip = best[previousRow + j - 1] == NoScore
                            ? NoScore
                            : best[previousRow + j - 1] + ScoreMatch + bonus[i];
                        int afterRun = NoScore;
                        int runBonus = 0;
                        if (cost[previousRow + j - 1] != NoScore)
                        {
                            runBonus = NextRunBonus(bonus[i], runs[previousRow + j - 1]);
                            afterRun = cost[previousRow + j - 1] + ScoreMatch + Math.Max(bonus[i], Math.Max(runBonus, BonusConsecutive));
                        }

                        if (afterRun != NoScore && afterRun >= afterSkip)
                        {
                            matched = afterRun;
                            run = runBonus;
                            flag = Consecutive;
                        }
                        else
                        {
                            matched = afterSkip;
                            run = bonus[i];
                        }
                    }
                }

                cost[row + j] = matched;
                runs[row + j] = run;

                // Skipping text[i] from best[i - 1, j]. The first skip after a match costs more than the ones that follow it.
                int skipped = NoScore;
                if (i > 0 && best[previousRow + j] != NoScore)
                {
                    int gap = cost[previousRow + j] == NoScore ? ScoreGapExtension : ScoreGapStart;
                    skipped = best[previousRow + j] + gap;
                }

                if (matched != NoScore && matched >= skipped)
                {
                    best[row + j] = matched;
                    flag |= FromMatch;
                }
                else
                {
                    best[row + j] = skipped;
                }

                flags[row + j] = flag;
            }
        }

        // The alignment ends at the highest score of the last word character. The earliest end wins a tie.
        int end = -1;
        int endScore = NoScore;
        for (int i = m - 1; i < n; i++)
        {
            int candidateScore = cost[(i * m) + m - 1];
            if (candidateScore > endScore)
            {
                endScore = candidateScore;
                end = i;
            }
        }

        if (end < 0)
        {
            score = 0;
            return false;
        }

        // Walk back through the table to read off the positions of this alignment.
        int[] positions = buffers.Positions;
        int index = end;
        int column = m - 1;
        positions[column] = index;
        while (column > 0)
        {
            if ((flags[(index * m) + column] & Consecutive) != 0)
            {
                index--;
                column--;
            }
            else
            {
                // The score of the prefix is in best[index - 1, column - 1]. Find the character where that score came from.
                index--;
                column--;
                while ((flags[(index * m) + column] & FromMatch) == 0)
                {
                    index--;
                }
            }

            positions[column] = index;
        }

        score = endScore;
        return true;
    }

    /// <summary>
    /// fzf's algorithm v1 for one word: the first match from the left, then the last match of each character from the right, so that the window of the
    /// match is as short as this scan can make it. It is used for long candidates.
    /// </summary>
    private static bool AlignGreedy(FuzzyWord word, string text, Buffers buffers, out int score)
    {
        int m = word.Text.Length;
        buffers.EnsurePositions(m);
        int[] positions = buffers.Positions;

        int from = 0;
        for (int j = 0; j < m; j++)
        {
            int k = from;
            while (k < text.Length && !SameCharacter(text[k], word, j))
            {
                k++;
            }

            if (k == text.Length)
            {
                score = 0;
                return false;
            }

            positions[j] = k;
            from = k + 1;
        }

        int back = positions[m - 1];
        for (int j = m - 1; j >= 0; j--)
        {
            while (!SameCharacter(text[back], word, j))
            {
                back--;
            }

            positions[j] = back;
            back--;
        }

        score = AlignmentScore(positions, m, buffers.Bonus);
        return true;
    }

    /// <summary>
    /// The score of an alignment, counted as <see cref="AlignDynamic"/> counts it: each match with its bonus, a run with its inherited bonus, and
    /// each gap before a match. The first character gets its bonus multiplied.
    /// </summary>
    private static int AlignmentScore(int[] positions, int length, int[] bonus)
    {
        int total = 0;
        int runBonus = 0;
        for (int j = 0; j < length; j++)
        {
            int at = positions[j];
            if (j == 0)
            {
                runBonus = bonus[at];
                total += ScoreMatch + (bonus[at] * BonusFirstCharMultiplier);
            }
            else if (at == positions[j - 1] + 1)
            {
                runBonus = NextRunBonus(bonus[at], runBonus);
                total += ScoreMatch + Math.Max(bonus[at], Math.Max(runBonus, BonusConsecutive));
            }
            else
            {
                int skipped = at - positions[j - 1] - 1;
                runBonus = bonus[at];
                total += ScoreMatch + bonus[at] + ScoreGapStart + ((skipped - 1) * ScoreGapExtension);
            }
        }

        return total;
    }

    /// <summary>
    /// The first bonus of a run after one more consecutive character with bonus <paramref name="bonus"/>, as fzf keeps it: a boundary bonus that
    /// is larger than the one the run has so far replaces it. So a run that starts at a boundary keeps that boundary's bonus for the rest of the run.
    /// </summary>
    private static int NextRunBonus(int bonus, int runBonus)
    {
        return bonus >= BonusBoundary && bonus > runBonus ? bonus : runBonus;
    }

    /// <summary>Whether the candidate's character is the word's character at <paramref name="j"/>, as the word's case rule decides.</summary>
    private static bool SameCharacter(char character, FuzzyWord word, int j)
    {
        return word.CaseSensitive
            ? character == word.Text[j]
            : char.ToLowerInvariant(character) == word.Folded[j];
    }

    /// <summary>The working tables. They are kept per thread and grow as needed.</summary>
    private sealed class Buffers
    {
        /// <summary>The bonus of each candidate character.</summary>
        public int[] Bonus { get; private set; } = [];

        /// <summary>The score of each match cell, for the table of a word.</summary>
        public int[] Cost { get; private set; } = [];

        /// <summary>The best score of each cell, for the table of a word.</summary>
        public int[] Best { get; private set; } = [];

        /// <summary>The first bonus of the run that each match cell belongs to (fzf's <c>firstBonus</c>).</summary>
        public int[] Runs { get; private set; } = [];

        /// <summary>The flags of each cell.</summary>
        public byte[] Flags { get; private set; } = [];

        /// <summary>The positions of one word's alignment.</summary>
        public int[] Positions { get; private set; } = [];

        /// <summary>The positions of all the words of the current match, before they are sorted.</summary>
        public List<int> Found { get; } = [];

        public void EnsureBonus(int length)
        {
            if (Bonus.Length < length)
            {
                Bonus = new int[length];
            }
        }

        public void EnsurePositions(int wordLength)
        {
            if (Positions.Length < wordLength)
            {
                Positions = new int[wordLength];
            }
        }

        public void EnsureTable(int length, int wordLength)
        {
            int cells = length * wordLength;
            if (Cost.Length < cells)
            {
                Cost = new int[cells];
                Best = new int[cells];
                Runs = new int[cells];
                Flags = new byte[cells];
            }

            EnsurePositions(wordLength);
        }
    }
}
