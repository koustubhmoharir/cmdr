using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tests;

/// <summary>
/// The colours of the Tables and views outline: the base the variant colours are picked against, the selection chip with its fallbacks, and the
/// bright and dark variants of the section names and table headers.
/// </summary>
public sealed class OutlineColorsTests
{
    private static readonly Color Light = new(0xD0, 0xD0, 0xD0);
    private static readonly Color Dark = new(0x1E, 0x1E, 0x1E);
    private static readonly Color White = new(0xFF, 0xFF, 0xFF);
    private static readonly Color Black = new(0x00, 0x00, 0x00);
    private static readonly Color Blue = new(0x26, 0x4F, 0x78);
    private static readonly Color Bright = new(0x8F, 0xA3, 0xB8);
    private static readonly Color DarkName = new(0x4F, 0x62, 0x75);
    private static readonly Color TerminalBackground = new(0x10, 0x10, 0x10);

    [Fact]
    public void A_chip_of_an_explicit_colour_is_drawn_on_it_with_black_or_white_text_and_keeps_the_style()
    {
        var role = new Attribute(Light, Dark, TextStyle.Bold);

        Attribute chip = OutlineColors.Chip(role, null, new Attribute(White, Blue));

        Assert.Equal(Light, chip.Background);
        Assert.Equal(Black, chip.Foreground);
        Assert.True(chip.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void A_chip_of_a_dark_explicit_colour_has_white_text()
    {
        var role = new Attribute(Blue, Dark);

        Attribute chip = OutlineColors.Chip(role, null, new Attribute(White, Blue));

        Assert.Equal(Blue, chip.Background);
        Assert.Equal(White, chip.Foreground);
    }

    [Fact]
    public void A_chip_with_no_colour_of_its_own_takes_the_terminal_default_foreground_when_the_terminal_reported_both_colours()
    {
        var role = new Attribute(Color.None, Color.None, TextStyle.Bold);
        var terminal = new Attribute(Light, TerminalBackground);

        Attribute chip = OutlineColors.Chip(role, terminal, new Attribute(White, Blue));

        Assert.Equal(Light, chip.Background);
        Assert.Equal(Black, chip.Foreground);
        Assert.True(chip.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void A_chip_with_no_colour_of_its_own_is_drawn_in_the_focus_colours_with_its_style_when_the_terminal_defaults_are_unknown()
    {
        var role = new Attribute(Color.None, Color.None, TextStyle.Bold);
        var focus = new Attribute(White, Blue);

        Attribute none = OutlineColors.Chip(role, null, focus);
        Attribute partial = OutlineColors.Chip(role, new Attribute(Light, Color.None), focus);

        foreach (Attribute chip in new[] { none, partial })
        {
            Assert.Equal(White, chip.Foreground);
            Assert.Equal(Blue, chip.Background);
            Assert.True(chip.Style.HasFlag(TextStyle.Bold));
        }
    }

    [Fact]
    public void The_base_is_the_normal_background_when_it_is_explicit()
    {
        var normal = new Attribute(Light, Dark);

        Assert.Equal(Dark, OutlineColors.Base(normal, new Attribute(Light, TerminalBackground)));
        Assert.Equal(Dark, OutlineColors.Base(normal, null));
    }

    [Fact]
    public void The_base_is_the_terminal_background_when_the_normal_one_is_unset_and_the_terminal_reported_one()
    {
        var normal = new Attribute(Color.None, Color.None);

        Assert.Equal(TerminalBackground, OutlineColors.Base(normal, new Attribute(Light, TerminalBackground)));
    }

    [Fact]
    public void The_base_is_the_unset_normal_background_when_nothing_is_explicit()
    {
        var normal = new Attribute(Color.None, Color.None);

        Assert.Equal(Color.None, OutlineColors.Base(normal, null));
        Assert.Equal(Color.None, OutlineColors.Base(normal, new Attribute(Light, Color.None)));
    }

    [Fact]
    public void The_section_name_and_the_table_header_are_bright_on_a_dark_or_unset_base()
    {
        Assert.Equal(Bright, OutlineColors.SectionName(Dark));
        Assert.Equal(new Color(0xEB, 0xCB, 0x8B), OutlineColors.TableHeader(Dark));
        Assert.Equal(Bright, OutlineColors.SectionName(Color.None));
        Assert.Equal(new Color(0xEB, 0xCB, 0x8B), OutlineColors.TableHeader(Color.None));
    }

    [Fact]
    public void The_section_name_and_the_table_header_are_dark_on_a_white_base()
    {
        Assert.Equal(DarkName, OutlineColors.SectionName(White));
        Assert.Equal(new Color(0x79, 0x55, 0x0B), OutlineColors.TableHeader(White));
    }
    [Fact]
    public void Names_and_types_pick_distinct_colors_for_dark_and_light_backgrounds()
    {
        Assert.Equal(new Color(0x8F, 0xA3, 0xB8), OutlineColors.Schema(Dark));
        Assert.Equal(new Color(0x4F, 0x62, 0x75), OutlineColors.Schema(White));
        Assert.Equal(new Color(0xC2, 0xB4, 0xD8), OutlineColors.Name(Dark));
        Assert.Equal(new Color(0x69, 0x54, 0x80), OutlineColors.Name(White));
        Assert.Equal(new Color(0x9F, 0xCE, 0xAF), OutlineColors.ColumnName(Dark));
        Assert.Equal(new Color(0x29, 0x64, 0x44), OutlineColors.ColumnName(White));
        Assert.Equal(new Color(0x91, 0xA6, 0xB5), OutlineColors.ColumnType(Dark));
        Assert.Equal(new Color(0x57, 0x6B, 0x79), OutlineColors.ColumnType(White));
        foreach (Color background in new[] { Dark, White })
        {
            Assert.True(ColorContrast.ContrastRatio(OutlineColors.ColumnName(background), background) >
                ColorContrast.ContrastRatio(OutlineColors.ColumnType(background), background));
        }
    }
}
