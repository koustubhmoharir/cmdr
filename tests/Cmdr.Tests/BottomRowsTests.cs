using System.Reflection;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using static Cmdr.Tests.LayoutRig;

namespace Cmdr.Tests;

/// <summary>
/// The bottom rows of the window: the search bar while it is open, the message line with the file of the focused row and the mode, and the
/// hints on the last row. A message or an error replaces the status for its time, and the hints stay.
/// </summary>
[Collection("Terminal GUI")]
public sealed class BottomRowsTests
{
    private const int Width = 120;
    private const int Height = 40;

    [Fact]
    public void With_the_search_closed_the_message_line_is_above_the_hints_and_shows_the_mode()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            SearchBar bar = Field<SearchBar>(controller, "_searchBar");
            Assert.False(bar.Visible);

            Assert.Contains("^Q Quit", RowText(app, Height - 1));
            Assert.Equal("[run]", RowText(app, Height - 2).Substring(Width - 5));
            Assert.Equal(string.Empty, RowText(app, Height - 2)[..(Width - 5)].Trim());
        });
    }

    [Fact]
    public void With_the_search_open_the_find_bar_is_above_the_message_line_and_the_hints_stay_below_it()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            SearchBar bar = Field<SearchBar>(controller, "_searchBar");
            CommandListView list = Field<CommandListView>(controller, "_list");
            list.SetFocus();
            app.LayoutAndDraw();

            Assert.True(controller.OnGlobalKey((Key)'/'));
            app.LayoutAndDraw();

            Assert.True(bar.Visible);
            Assert.Equal(Height - 3, bar.Frame.Y);
            Assert.Equal("[run]", RowText(app, Height - 2).Substring(Width - 5));
            Assert.Contains("^Q Quit", RowText(app, Height - 1));
        });
    }

    [Fact]
    public void A_base_row_names_its_file_and_says_it_is_read_only()
    {
        using TempChain temp = TempChain.Open();
        ConfigSource source = temp.Session.Sources.Single(file => file.IsBase);

        Run(temp.Session, (app, controller) =>
        {
            Call(controller, "FocusKey", source);
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();

            Assert.Equal(source.DisplayPath + " (base, read-only)", StatusOf(app));
        });
    }

    [Fact]
    public void A_row_of_the_opened_file_names_that_file_and_a_base_command_names_the_base_file()
    {
        using TempChain temp = TempChain.Open();
        CommandEntry own = temp.Session.AllEntries.Single(entry => entry.Name == "mine");
        CommandEntry shared = temp.Session.AllEntries.Single(entry => entry.Name == "tool");
        string baseStatus = shared.Source.DisplayPath + " (base, read-only)";

        Run(temp.Session, (app, controller) =>
        {
            Call(controller, "FocusKey", own);
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();
            Assert.Equal(own.Source.DisplayPath, StatusOf(app));

            Call(controller, "FocusKey", shared);
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();
            Assert.Equal(baseStatus, StatusOf(app));
        });
    }

    [Fact]
    public void A_config_without_a_base_file_names_no_file_on_the_message_line()
    {
        using TempSession temp = TempSession.Sample();
        CommandEntry command = temp.Session.AllEntries.First();

        Run(temp.Session, (app, controller) =>
        {
            Call(controller, "FocusKey", command);
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();

            Assert.Equal(string.Empty, StatusOf(app));
            Assert.Equal("[run]", RowText(app, Height - 2).Substring(Width - 5));
        });
    }

    [Fact]
    public void Edit_mode_shows_edit_at_the_right_of_the_message_line()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);

        Run(temp, Width, Height, (app, controller) =>
        {
            Assert.Equal("[edit]", RowText(app, Height - 2).Substring(Width - 6).TrimEnd());
        });
    }

    [Fact]
    public void A_message_replaces_the_status_and_an_error_is_red_while_the_hints_stay()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            string hints = Field<HintsLine>(controller, "_hints").Shown.Text;

            Call(controller, "ShowMessage", "Something happened", false);
            app.LayoutAndDraw();
            Assert.StartsWith("Something happened", RowText(app, Height - 2), StringComparison.Ordinal);
            Assert.NotEqual(Shared.Tui.StatusColors.Error, CellAttribute(app, Height - 2, 0)?.Foreground);
            Assert.Equal(hints, Field<HintsLine>(controller, "_hints").Shown.Text);
            Assert.Contains("^Q Quit", RowText(app, Height - 1));

            Call(controller, "ShowMessage", "Log: boom", true);
            app.LayoutAndDraw();
            Assert.StartsWith("Log: boom", RowText(app, Height - 2), StringComparison.Ordinal);
            Assert.Equal(Shared.Tui.StatusColors.Error, CellAttribute(app, Height - 2, 0)?.Foreground);
            Assert.Equal(hints, Field<HintsLine>(controller, "_hints").Shown.Text);
            Assert.Contains("^Q Quit", RowText(app, Height - 1));

            // The message expires: the status comes back, and the hints were never replaced.
            typeof(MainController).GetField("_messageUntil", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(controller, DateTimeOffset.UtcNow.AddSeconds(-1));
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();
            Assert.Equal("[run]", RowText(app, Height - 2).Substring(Width - 5));
            Assert.Equal(hints, Field<HintsLine>(controller, "_hints").Shown.Text);
        });
    }

    [Fact]
    public void While_input_values_are_listed_the_listing_text_is_the_left_part_and_a_message_replaces_it_for_its_time()
    {
        using TempSession temp = TempSession.Sample();
        CommandEntry command = temp.Session.AllEntries.First();

        Run(temp, Width, Height, (app, controller) =>
        {
            string hints = Field<HintsLine>(controller, "_hints").Shown.Text;
            object listing = Preparation(Kind("Listing"), command);
            ((System.Collections.IList)Field<object>(controller, "_preparations")).Add(listing);
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();

            Assert.StartsWith("Listing input values…", RowText(app, Height - 2), StringComparison.Ordinal);
            Assert.Equal("[run]", RowText(app, Height - 2).Substring(Width - 5));
            Assert.Equal(hints, Field<HintsLine>(controller, "_hints").Shown.Text);

            Call(controller, "ShowMessage", "Start cancelled", false);
            app.LayoutAndDraw();
            Assert.StartsWith("Start cancelled", RowText(app, Height - 2), StringComparison.Ordinal);

            typeof(MainController).GetField("_messageUntil", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(controller, DateTimeOffset.UtcNow.AddSeconds(-1));
            Call(controller, "OnFastTick");
            app.LayoutAndDraw();
            Assert.StartsWith("Listing input values…", RowText(app, Height - 2), StringComparison.Ordinal);
        });
    }

    /// <summary>The file on the message line: its text up to the mode at the right edge, trimmed.</summary>
    private static string StatusOf(IApplication app) => RowText(app, Height - 2)[..(Width - 5)].Trim();

    /// <summary>A preparation of the given kind for the command, as the controller records it while a listing runs.</summary>
    private static object Preparation(object kind, CommandEntry command)
    {
        Type type = typeof(MainController).GetNestedType("ActivePreparation", BindingFlags.NonPublic)!;
        return Activator.CreateInstance(type, kind, new List<CommandEntry> { command }, new CancellationTokenSource())!;
    }

    private static object Kind(string name) =>
        Enum.Parse(typeof(MainController).GetNestedType("PreparationKind", BindingFlags.NonPublic)!, name);
}
