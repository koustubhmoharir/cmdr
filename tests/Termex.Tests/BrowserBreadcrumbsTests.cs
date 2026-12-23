using Shared.Tui;
using Termex;

namespace Termex.Tests;

public class BrowserBreadcrumbsTests
{
    [Fact]
    public void Layout_reserves_edit_cells_and_maps_segments_to_paths()
    {
        string root = Path.GetPathRoot(Path.GetFullPath("."))!;
        string path = Path.Combine(root, "alpha", "beta");
        var pieces = BrowserBreadcrumbs.Layout(path, 80);
        Assert.Equal(new[] { root, Path.Combine(root, "alpha"), path }, pieces.Where(p => p.Path != null).Select(p => p.Path));
        Assert.All(pieces, p => Assert.InRange(p.X + TextWidth.Columns(p.Text), 1, 79));
    }

    [Fact]
    public void Narrow_layout_keeps_last_segment_and_clips_unicode_by_columns()
    {
        string path = Path.Combine(Path.GetPathRoot(Path.GetFullPath("."))!, "parent", "界面");
        var pieces = BrowserBreadcrumbs.Layout(path, 8);
        Assert.Contains(pieces, p => p.Text.Contains('…'));
        Assert.Equal(path, pieces.Last(p => p.Path != null).Path);
        Assert.All(pieces, p => Assert.True(p.X + TextWidth.Columns(p.Text) <= 7));
    }
}
