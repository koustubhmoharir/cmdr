using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The values of a choice popup: the matching of the values to a text (a case-insensitive substring, in the listed order), the marked parts of
/// a value (every occurrence, none for an empty text), and the drawing of a marked part bold and underlined.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ChoiceListSourceTests
{
    [Fact]
    public void Matching_keeps_the_values_that_contain_the_text_ignoring_case_in_the_listed_order()
    {
        string[] values = { "Beta", "alpha", "gamma-BETA", "delta" };

        Assert.Equal(new[] { "Beta", "gamma-BETA" }, ChoiceListSource.Matching(values, "bet"));
        Assert.Equal(new[] { "alpha" }, ChoiceListSource.Matching(values, "ALP"));
        Assert.Equal(values, ChoiceListSource.Matching(values, string.Empty));
        Assert.Empty(ChoiceListSource.Matching(values, "zeta"));
    }

    [Fact]
    public void The_match_ranges_are_every_case_insensitive_occurrence_and_none_for_empty_text()
    {
        Assert.Equal(new[] { (6, 3) }, ChoiceListSource.MatchRanges("Gamma-BETA", "bet"));
        Assert.Equal(new[] { (0, 2), (2, 2) }, ChoiceListSource.MatchRanges("aaaa", "aa"));
        Assert.Empty(ChoiceListSource.MatchRanges("beta", string.Empty));
        Assert.Empty(ChoiceListSource.MatchRanges("beta", "delta"));
    }

    [Fact]
    public void The_matching_parts_of_a_value_are_drawn_bold_and_underlined_and_the_rest_is_not()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(30, 3);
        string[] values = { "beta", "Gamma-BETA" };
        var list = new ListView { X = 0, Y = 0, Width = 20, Height = 2, CanFocus = false, Source = new ChoiceListSource(values, "BET") };
        list.SelectedItem = 0;
        var window = new Window { X = 0, Y = 0, Width = 30, Height = 3, BorderStyle = LineStyle.None };
        window.Add(list);

        string[] rows = Array.Empty<string>();
        var styles = new TextStyle[2][];
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            list.SetNeedsDraw();
            app.LayoutAndDraw();
            var driver = app.Driver!;
            for (int r = 0; r < 2; r++)
            {
                var text = new System.Text.StringBuilder();
                styles[r] = new TextStyle[20];
                for (int c = 0; c < 20; c++)
                {
                    Cell cell = driver.Contents![r, c];
                    text.Append(cell.Grapheme);
                    styles[r][c] = cell.Attribute?.Style ?? TextStyle.None;
                }

                rows = rows.Append(text.ToString().TrimEnd()).ToArray();
            }

            app.RequestStop(window);
            return false;
        });
        app.Run(window);

        Assert.Equal(new[] { "beta", "Gamma-BETA" }, rows);

        // Each row's plain style is the style of a column that does not match; a matched column is that style with bold and underline.
        // "beta": the first three columns match. "Gamma-BETA": columns 6 to 8 match.
        AssertMarked(styles[0], 0, 3, 20);
        AssertMarked(styles[1], 6, 9, 20);
    }

    /// <summary>The columns from <paramref name="from"/> to <paramref name="to"/> are the plain style with bold and underline, the others the plain style.</summary>
    private static void AssertMarked(TextStyle[] row, int from, int to, int width)
    {
        const TextStyle Mark = TextStyle.Bold | TextStyle.Underline;
        TextStyle plain = row[width - 1];
        for (int c = 0; c < width; c++)
        {
            TextStyle expected = c >= from && c < to ? plain | Mark : plain;
            Assert.True(expected == row[c], $"column {c}: expected {expected}, drawn {row[c]}");
        }
    }
}
