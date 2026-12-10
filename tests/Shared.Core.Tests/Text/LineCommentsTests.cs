using Shared.Core;

namespace Shared.Core.Tests.Text;

/// <summary>
/// <see cref="LineComments.Toggle"/>: the edits of a comment and of an uncomment on ranges of lines, the blank lines, and the guards. The
/// expected texts are the ones an editor shows after the edits are applied (see <see cref="Apply"/>).
/// </summary>
public sealed class LineCommentsTests
{
    private const string Prefix = "--";

    [Fact]
    public void Comments_every_non_blank_line_at_the_smallest_indent()
    {
        string[] lines = ["    select 1", "  from t", "      where x"];

        LineEdit[] edits = Toggle(lines, 0, 2);

        Assert.Equal(
            [new LineEdit(0, 2, 0, "-- "), new LineEdit(1, 2, 0, "-- "), new LineEdit(2, 2, 0, "-- ")],
            edits);
        Assert.Equal(["  --   select 1", "  -- from t", "  --     where x"], Apply(lines, edits));
    }

    [Fact]
    public void Comments_at_column_zero_when_some_line_has_no_indent()
    {
        string[] lines = ["select 1", "    from t"];

        Assert.Equal(["-- select 1", "--     from t"], Apply(lines, Toggle(lines, 0, 1)));
    }

    [Fact]
    public void Blank_lines_are_skipped_when_commenting()
    {
        string[] lines = ["select 1", "", "   \t ", "from t"];

        LineEdit[] edits = Toggle(lines, 0, 3);

        Assert.Equal([new LineEdit(0, 0, 0, "-- "), new LineEdit(3, 0, 0, "-- ")], edits);
        Assert.Equal(["-- select 1", "", "   \t ", "-- from t"], Apply(lines, edits));
    }

    [Fact]
    public void Blank_lines_are_skipped_when_uncommenting()
    {
        string[] lines = ["-- a", "", "--b", "   "];

        LineEdit[] edits = Toggle(lines, 0, 3);

        Assert.Equal([new LineEdit(0, 0, 3, string.Empty), new LineEdit(2, 0, 2, string.Empty)], edits);
        Assert.Equal(["a", "", "b", "   "], Apply(lines, edits));
    }

    [Fact]
    public void Uncomments_when_every_non_blank_line_is_commented_and_removes_the_space_after_the_prefix()
    {
        string[] lines = ["  -- select 1", "  -- from t"];

        LineEdit[] edits = Toggle(lines, 0, 1);

        Assert.Equal([new LineEdit(0, 2, 3, string.Empty), new LineEdit(1, 2, 3, string.Empty)], edits);
        Assert.Equal(["  select 1", "  from t"], Apply(lines, edits));
    }

    [Fact]
    public void Uncomment_without_a_space_after_the_prefix_removes_only_the_prefix()
    {
        string[] lines = ["--select 1", "\t--from t"];

        LineEdit[] edits = Toggle(lines, 0, 1);

        Assert.Equal([new LineEdit(0, 0, 2, string.Empty), new LineEdit(1, 1, 2, string.Empty)], edits);
        Assert.Equal(["select 1", "\tfrom t"], Apply(lines, edits));
    }

    [Fact]
    public void Uncomment_of_a_prefix_at_the_end_of_a_line_removes_the_prefix()
    {
        string[] lines = ["--"];

        Assert.Equal([""], Apply(lines, Toggle(lines, 0, 0)));
    }

    [Fact]
    public void Mixed_lines_are_all_commented_and_the_commented_ones_get_another_prefix()
    {
        string[] lines = ["-- a", "b", "  -- c"];

        LineEdit[] edits = Toggle(lines, 0, 2);

        Assert.Equal(
            [new LineEdit(0, 0, 0, "-- "), new LineEdit(1, 0, 0, "-- "), new LineEdit(2, 0, 0, "-- ")],
            edits);
        Assert.Equal(["-- -- a", "-- b", "--   -- c"], Apply(lines, edits));
    }

    [Fact]
    public void A_line_with_the_prefix_later_in_it_is_not_commented_and_so_the_range_is_commented()
    {
        string[] lines = ["select 1 -- note", "-- from t"];

        Assert.Equal(["-- select 1 -- note", "-- -- from t"], Apply(lines, Toggle(lines, 0, 1)));
    }

    [Fact]
    public void Uncomment_ignores_the_blank_lines_of_the_range_when_deciding()
    {
        string[] lines = ["", "-- a", "   "];

        Assert.Equal(["", "a", "   "], Apply(lines, Toggle(lines, 0, 2)));
    }

    [Fact]
    public void An_all_blank_range_is_commented_at_column_zero_of_each_line()
    {
        string[] lines = ["", "   ", "\t"];

        LineEdit[] edits = Toggle(lines, 0, 2);

        Assert.Equal([new LineEdit(0, 0, 0, "-- "), new LineEdit(1, 0, 0, "-- "), new LineEdit(2, 0, 0, "-- ")], edits);
        Assert.Equal(["-- ", "--    ", "-- \t"], Apply(lines, edits));
    }

    [Fact]
    public void A_single_line_is_commented_and_uncommented()
    {
        string[] lines = ["  select 1"];

        string[] commented = Apply(lines, Toggle(lines, 0, 0));
        Assert.Equal(["  -- select 1"], commented);
        Assert.Equal(["  select 1"], Apply(commented, Toggle(commented, 0, 0)));
    }

    [Fact]
    public void A_single_blank_line_gets_the_prefix_at_column_zero()
    {
        string[] lines = ["  "];

        Assert.Equal([new LineEdit(0, 0, 0, "-- ")], Toggle(lines, 0, 0));
    }

    [Fact]
    public void A_range_inside_the_lines_edits_only_its_lines()
    {
        string[] lines = ["a", "b", "c", "d"];

        LineEdit[] edits = Toggle(lines, 1, 2);

        Assert.Equal([new LineEdit(1, 0, 0, "-- "), new LineEdit(2, 0, 0, "-- ")], edits);
    }

    [Fact]
    public void Null_lines_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => LineComments.Toggle(null!, 0, 0, Prefix));
    }

    [Fact]
    public void Null_prefix_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => LineComments.Toggle(["a"], 0, 0, null!));
    }

    [Fact]
    public void Empty_prefix_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => LineComments.Toggle(["a"], 0, 0, string.Empty));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 2)]
    [InlineData(1, 0)]
    [InlineData(2, 2)]
    public void A_range_outside_the_lines_or_backwards_is_rejected(int firstLine, int lastLine)
    {
        string[] lines = ["a", "b"];

        Assert.Throws<ArgumentOutOfRangeException>(() => LineComments.Toggle(lines, firstLine, lastLine, Prefix));
    }

    /// <summary>Toggles the comment on a range of the lines.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="firstLine">The first line of the range.</param>
    /// <param name="lastLine">The last line of the range.</param>
    /// <returns>The edits, as an array.</returns>
    private static LineEdit[] Toggle(IReadOnlyList<string> lines, int firstLine, int lastLine) =>
        LineComments.Toggle(lines, firstLine, lastLine, Prefix).ToArray();

    /// <summary>
    /// Applies the edits to the lines, as the editor does: each line's edits are applied from the last column to the first, so that the
    /// columns of the edits are the columns of the original line.
    /// </summary>
    /// <param name="lines">The lines before the edits.</param>
    /// <param name="edits">The edits.</param>
    /// <returns>The lines after the edits.</returns>
    private static string[] Apply(IReadOnlyList<string> lines, IEnumerable<LineEdit> edits)
    {
        string[] result = lines.ToArray();
        foreach (LineEdit edit in edits)
        {
            string text = result[edit.Line];
            result[edit.Line] = text.Remove(edit.Column, edit.RemoveLength).Insert(edit.Column, edit.Insert);
        }

        return result;
    }
}
