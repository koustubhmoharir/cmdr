using Dbx.Core.Activity;

namespace Dbx.Core.Tests.Activity;

/// <summary>The one-line form of query text.</summary>
public sealed class ActivityTextTests
{
    [Fact]
    public void Line_breaks_and_runs_of_white_space_become_one_space_and_the_ends_are_trimmed()
    {
        Assert.Equal("select a, b from t", ActivityText.OneLine("\n  select a,\r\n\t b\n\n  from t  \n"));
    }

    [Fact]
    public void Text_on_one_line_is_unchanged()
    {
        Assert.Equal("select 1", ActivityText.OneLine("select 1"));
    }

    [Fact]
    public void Null_and_blank_text_give_an_empty_line()
    {
        Assert.Equal(string.Empty, ActivityText.OneLine(null));
        Assert.Equal(string.Empty, ActivityText.OneLine(" \r\n\t "));
        Assert.Equal(string.Empty, ActivityText.OneLine(string.Empty));
    }

    [Fact]
    public void Inner_spaces_inside_a_literal_collapse_too()
    {
        Assert.Equal("select 'a b'", ActivityText.OneLine("select 'a    b'"));
    }
}
