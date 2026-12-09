using Mdedit.Core.Editing;

namespace Mdedit.Core.Tests.Editing;

/// <summary>
/// The differences between two texts: the one replacement that keeps the text around the first and last difference, and the replacements of
/// the lines that differ, which keep the lines between them where they are. Each replacement set is applied from the last to the first, and the
/// result must be the target text.
/// </summary>
public sealed class TextDiffTests
{
    [Theory]
    [InlineData("abc", "abc", 3, 0, "")]
    [InlineData("abc", "abXc", 2, 0, "X")]
    [InlineData("abXc", "abc", 2, 1, "")]
    [InlineData("one two three", "one 2 three", 4, 3, "2")]
    [InlineData("", "new", 0, 0, "new")]
    [InlineData("gone", "", 0, 4, "")]
    public void Middle_keeps_the_text_around_the_first_and_last_difference(string current, string target, int start, int removed, string inserted)
    {
        Assert.Equal((start, removed, inserted), TextDiff.Middle(current, target));
    }

    [Fact]
    public void Middle_never_splits_a_surrogate_pair()
    {
        // The two emoji share their high surrogate, so the difference starts at its low surrogate: the pair is replaced whole.
        (int start, int removed, string inserted) = TextDiff.Middle("a\U0001F600b", "a\U0001F601b");

        Assert.Equal(1, start);
        Assert.Equal("\U0001F601", inserted);
        Assert.Equal(2, removed);
    }

    [Fact]
    public void Equal_texts_have_no_replacements()
    {
        Assert.Empty(ReplacementsTo("# Title\n\nText.\n", "# Title\n\nText.\n"));
    }

    [Fact]
    public void One_changed_line_is_replaced_only_where_its_characters_differ()
    {
        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = ReplacementsTo("one\ntwo\nthree\n", "one\n2wo\nthree\n");

        Assert.Equal([(4, 1, "2")], replacements);
    }

    [Fact]
    public void Changes_in_the_first_and_the_last_line_leave_the_lines_between_them_alone()
    {
        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = ReplacementsTo("a\nb\nc\nd\ne\n", "A\nb\nc\nd\nE\n");

        Assert.Equal([(0, 1, "A"), (8, 1, "E")], replacements);
    }

    [Fact]
    public void Changes_in_the_first_and_the_last_of_many_lines_leave_the_lines_between_them_alone()
    {
        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = ReplacementsTo("one\ntwo\nthree\nfour\nfive\n", "ONE\ntwo\nthree\nfour\nFIVE\n");

        Assert.Equal([(0, 3, "ONE"), (19, 4, "FIVE")], replacements);
    }

    [Fact]
    public void A_line_inserted_at_the_start_is_an_insertion_at_0()
    {
        Assert.Equal([(0, 0, "a\n")], ReplacementsTo("b\nc\n", "a\nb\nc\n"));
    }

    [Fact]
    public void A_line_inserted_in_the_middle_is_an_insertion_at_its_place()
    {
        Assert.Equal([(2, 0, "b\n")], ReplacementsTo("a\nc\n", "a\nb\nc\n"));
    }

    [Fact]
    public void A_line_inserted_at_the_end_is_an_insertion_at_the_end()
    {
        Assert.Equal([(4, 0, "c\n")], ReplacementsTo("a\nb\n", "a\nb\nc\n"));
    }

    [Fact]
    public void A_line_deleted_at_the_start_middle_and_end_is_removed_with_its_line_break()
    {
        Assert.Equal([(0, 2, "")], ReplacementsTo("a\nb\nc\n", "b\nc\n"));
        Assert.Equal([(2, 2, "")], ReplacementsTo("a\nb\nc\n", "a\nc\n"));
        Assert.Equal([(4, 2, "")], ReplacementsTo("a\nb\nc\n", "a\nb\n"));
    }

    [Fact]
    public void Every_line_changed_from_LF_to_CRLF_is_one_carriage_return_inserted_at_its_line_end()
    {
        // Each "\r" is kept apart from the next by the "\n" between them, so the three are three replacements.
        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = ReplacementsTo("a\nb\nc\n", "a\r\nb\r\nc\r\n");

        Assert.Equal([(1, 0, "\r"), (3, 0, "\r"), (5, 0, "\r")], replacements);
    }

    [Fact]
    public void A_lone_carriage_return_line_break_changed_in_one_line_is_replaced_at_that_line_end()
    {
        Assert.Equal([(2, 1, "B")], ReplacementsTo("a\rb\rc", "a\rB\rc"));
    }

    [Fact]
    public void A_line_break_changed_from_LF_to_a_lone_carriage_return_is_one_replacement()
    {
        Assert.Equal([(1, 1, "\r")], ReplacementsTo("a\nb", "a\rb"));
    }

    [Fact]
    public void A_last_line_gaining_its_line_break_is_an_insertion_at_the_end()
    {
        Assert.Equal([(3, 0, "\n")], ReplacementsTo("a\nb", "a\nb\n"));
    }

    [Fact]
    public void A_last_line_losing_its_line_break_is_a_removal_at_the_end()
    {
        Assert.Equal([(3, 1, "")], ReplacementsTo("a\nb\n", "a\nb"));
    }

    [Fact]
    public void Replacements_do_not_split_a_surrogate_pair()
    {
        Assert.Equal([(1, 2, "\U0001F601")], ReplacementsTo("a\U0001F600\nb\n", "a\U0001F601\nb\n"));
    }

    [Fact]
    public void A_change_far_into_a_long_text_keeps_the_lines_between_two_changes()
    {
        string current = string.Concat(Enumerable.Range(0, 1100).Select(i => $"line {i}\n"));
        string target = current.Replace("line 10\n", "LINE 10\n", StringComparison.Ordinal).Replace("line 1090\n", "LINE 1090\n", StringComparison.Ordinal);

        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = ReplacementsTo(current, target);

        Assert.Equal(2, replacements.Count);
        Assert.Equal((current.IndexOf("line 10\n", StringComparison.Ordinal), 4, "LINE"), replacements[0]);
        Assert.Equal((current.IndexOf("line 1090\n", StringComparison.Ordinal), 4, "LINE"), replacements[1]);
    }

    [Fact]
    public void When_more_lines_differ_than_the_cap_the_text_is_one_replacement_as_Middle_gives_it()
    {
        // Every line changes, so the edit distance is more than MaxEditLines and the lines are not diffed.
        string current = string.Concat(Enumerable.Range(0, TextDiff.MaxEditLines + 100).Select(i => $"a{i}\n"));
        string target = string.Concat(Enumerable.Range(0, TextDiff.MaxEditLines + 100).Select(i => $"b{i}\n"));

        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = ReplacementsTo(current, target);

        Assert.Equal([TextDiff.Middle(current, target)], replacements);
    }

    // The replacements, applied from the last to the first as the window applies them. The result must be the target.
    private static IReadOnlyList<(int Start, int Removed, string Inserted)> ReplacementsTo(string current, string target)
    {
        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = TextDiff.Replacements(current, target);

        string text = current;
        for (int i = replacements.Count - 1; i >= 0; i--)
        {
            (int start, int removed, string inserted) = replacements[i];
            text = text[..start] + inserted + text[(start + removed)..];
        }

        Assert.Equal(target, text);
        return replacements;
    }
}
