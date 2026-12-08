using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

public sealed class GroupDetailsTests : IDisposable
{
    private readonly TempSession _temp = TempSession.Sample(SessionMode.Edit);

    public void Dispose() => _temp.Dispose();

    private CmdrSession Session => _temp.Session;

    private GroupEntry Group(string name) => Session.AllGroups.Single(g => g.Name == name);

    private string Resolved(params string[] relative) =>
        Path.GetFullPath(Path.Combine(new[] { Session.ConfigDir }.Concat(relative).ToArray()));

    [Fact]
    public void Group_lines_are_mode_cwd_env_then_description()
    {
        IReadOnlyList<string> lines = DetailsText.Plain(DetailsText.GroupLines(Group("mid"), Session.ConfigDir));

        Assert.Equal(
            new[]
            {
                "mode: parallel",
                "cwd: sub → " + Resolved("src", "sub"),
                "Y=2",
                "GONE (unset)",
                "Line one",
                "Line two",
                "Line three",
                "Line four",
            },
            lines);
    }

    private static (string Text, DetailsStyle Style)[] Spans(DetailsLine line) =>
        line.Spans.Select(span => (span.Text, span.Style)).ToArray();

    [Fact]
    public void Group_lines_style_the_mode_cwd_and_env_pieces()
    {
        IReadOnlyList<DetailsLine> lines = DetailsText.GroupLines(Group("mid"), Session.ConfigDir);

        Assert.Equal(new[] { ("mode: ", DetailsStyle.Label), ("parallel", DetailsStyle.Normal) }, Spans(lines[0]));
        Assert.Equal(
            new[]
            {
                ("cwd: ", DetailsStyle.Label),
                ("sub", DetailsStyle.Path),
                (" → ", DetailsStyle.Faint),
                (Resolved("src", "sub"), DetailsStyle.Path),
            },
            Spans(lines[1]));
        Assert.Equal(
            new[] { ("Y", DetailsStyle.EnvName), ("=", DetailsStyle.Faint), ("2", DetailsStyle.EnvValue) },
            Spans(lines[2]));
        Assert.Equal(new[] { ("GONE", DetailsStyle.EnvName), (" (unset)", DetailsStyle.Unset) }, Spans(lines[3]));
        Assert.Equal(new[] { ("Line one", DetailsStyle.Normal) }, Spans(lines[4]));
    }

    [Fact]
    public void Group_cwd_shown_once_is_one_path_span()
    {
        IReadOnlyList<DetailsLine> lines = DetailsText.GroupLines(Group("other"), Session.ConfigDir);

        Assert.Equal(
            new[] { ("cwd: ", DetailsStyle.Label), (Session.ConfigDir, DetailsStyle.Path) },
            Spans(lines[1]));
    }

    [Fact]
    public void Absolute_cwd_setting_equal_to_the_resolved_path_is_shown_once()
    {
        string absolute = Resolved("src");
        var group = Session.AddGroup(null, new GroupSettings("abs", null, GroupMode.Parallel, absolute, null));

        Assert.Equal("cwd: " + absolute, DetailsText.Plain(DetailsText.GroupLines(group, Session.ConfigDir))[1]);
    }

    [Fact]
    public void Exclusive_group_shows_mode_exclusive()
    {
        var group = Session.AddGroup(null, new GroupSettings("excl", null, GroupMode.Exclusive, null, null));

        Assert.Equal("mode: exclusive", DetailsText.Plain(DetailsText.GroupLines(group, Session.ConfigDir))[0]);
    }

    [Fact]
    public void Top_group_with_a_cwd_setting_shows_setting_and_resolved_path()
    {
        IReadOnlyList<string> lines = DetailsText.Plain(DetailsText.GroupLines(Group("top"), Session.ConfigDir));

        Assert.Equal("cwd: src → " + Resolved("src"), lines[1]);
        Assert.Equal("X=1", lines[2]);
        Assert.Equal("Y (unset)", lines[3]);
    }

    [Fact]
    public void Without_a_cwd_setting_only_the_resolved_path_is_shown_through_the_ancestors()
    {
        IReadOnlyList<string> lines = DetailsText.Plain(DetailsText.GroupLines(Group("deep"), Session.ConfigDir));

        Assert.Equal("mode: sequential", lines[0]);
        Assert.Equal("cwd: " + Resolved("src", "sub"), lines[1]);
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void Group_without_env_or_description_has_only_mode_and_cwd()
    {
        IReadOnlyList<string> lines = DetailsText.Plain(DetailsText.GroupLines(Group("other"), Session.ConfigDir));

        Assert.Equal(new[] { "mode: parallel", "cwd: " + Session.ConfigDir }, lines);
    }

    [Fact]
    public void Descriptions_are_not_cut()
    {
        Assert.Equal(new[] { "a", "b", "c", "d" }, DetailsText.Plain(DetailsText.DescriptionLines("a\r\nb\nc\nd")));
        Assert.Empty(DetailsText.DescriptionLines(null));
        Assert.Empty(DetailsText.DescriptionLines(string.Empty));
    }
}
