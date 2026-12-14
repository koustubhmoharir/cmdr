using System.Drawing;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cmdr.Tests;

/// <summary>The main window's geometry, and the output pane's maximize toggle and the focus cycle that goes with it.</summary>
[Collection("Terminal GUI")]
public sealed class MainLayoutTests
{
    private const int Width = 120;
    private const int Height = 40;

    // The list is 40% of the width, at least 32 columns; the divider is the column after it, and the details take the rest.
    private const int ListWidth = 48;

    [Fact]
    public void Top_row_holds_the_list_and_the_details_under_their_headers_and_the_output_sits_below_them_above_the_bottom_rows()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneHeader listHeader = Field<PaneHeader>(controller, "_listHeader");
            CommandListView list = Field<CommandListView>(controller, "_list");
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            PaneHeader detailsHeader = Field<PaneHeader>(controller, "_detailsHeader");
            DetailsView details = Field<DetailsView>(controller, "_details");
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView output = Field<OutputView>(controller, "_output");
            HintsLine hints = Field<HintsLine>(controller, "_hints");
            MessageLine message = Field<MessageLine>(controller, "_messageLine");
            CommandListSource source = Field<CommandListSource>(controller, "_source");

            int top = Math.Min(Math.Max(4, source.Count + 1), Height * 60 / 100);
            Assert.Equal(new Rectangle(0, 0, ListWidth, 1), listHeader.Frame);
            Assert.Equal(new Rectangle(0, 1, ListWidth, top - 1), list.Frame);
            Assert.Equal(new Rectangle(ListWidth, 0, 1, top), divider.Frame);
            Assert.Equal(new Rectangle(ListWidth + 1, 0, Width - ListWidth - 1, 1), detailsHeader.Frame);
            Assert.Equal(new Rectangle(ListWidth + 1, 1, Width - ListWidth - 1, top - 1), details.Frame);

            // The output header sits under the top row, and the output directly under it, with no box around it.
            Assert.Equal(new Rectangle(0, top, Width, 1), header.Frame);
            Assert.Equal(new Rectangle(0, top + 1, Width, Height - top - 3), output.Frame);

            Assert.Equal(new Rectangle(0, Height - 1, Width, 1), hints.Frame);
            Assert.Equal(new Rectangle(0, Height - 2, Width, 1), message.Frame);
            Assert.Equal(message.Frame.Y, output.Frame.Bottom);
        });
    }

    [Fact]
    public void Top_row_is_capped_at_sixty_percent_of_the_window_when_the_list_is_longer()
    {
        var commands = Enumerable.Range(0, 100)
            .Select(i => (ItemSpec)new CommandSpec { Name = "c" + i, Program = "sh" })
            .ToList();
        using TempSession temp = TempSession.Open(new GroupSpec { Name = "many", Items = commands });

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            CommandListView list = Field<CommandListView>(controller, "_list");
            DetailsView details = Field<DetailsView>(controller, "_details");
            CommandListSource source = Field<CommandListSource>(controller, "_source");

            Assert.True(source.Count + 1 > Height * 60 / 100, "The list must not fit, for this test to mean anything.");
            Assert.Equal(Height * 60 / 100, divider.Frame.Height);
            Assert.Equal(Height * 60 / 100 - 1, list.Frame.Height);
            Assert.Equal(Height * 60 / 100 - 1, details.Frame.Height);
        });
    }

    [Fact]
    public void Top_row_is_at_least_four_rows_when_there_are_no_groups_or_commands()
    {
        using TempSession temp = TempSession.Open();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView output = Field<OutputView>(controller, "_output");

            // The file row of the opened file is the only line: the list has no group or command.
            Assert.Equal(1, Field<CommandListSource>(controller, "_source").Count);
            Assert.Equal(4, divider.Frame.Height);
            Assert.Equal(4, header.Frame.Y);
            Assert.Equal(5, output.Frame.Y);
        });
    }

    [Fact]
    public void Top_row_height_follows_the_list_when_a_group_is_collapsed_and_expanded()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            CommandListView list = Field<CommandListView>(controller, "_list");
            CommandListSource source = Field<CommandListSource>(controller, "_source");

            // The focus starts on the first row, the "top" group header. Left collapses it.
            int expanded = divider.Frame.Height;
            Assert.True(expanded > 4, $"Expected the sample list to be taller than the minimum, was {expanded}.");

            controller.OnListKey(Key.CursorLeft);
            app.LayoutAndDraw();
            int collapsedLines = source.Count;
            Assert.Equal(Math.Max(4, collapsedLines + 1), divider.Frame.Height);
            Assert.True(divider.Frame.Height < expanded, $"Collapsed {divider.Frame.Height}, expanded {expanded}.");
            Assert.Equal(list.Frame.Height + 1, divider.Frame.Height);

            // Right expands it again: the top row goes back to its first height.
            controller.OnListKey(Key.CursorRight);
            app.LayoutAndDraw();
            Assert.Equal(expanded, divider.Frame.Height);
        });
    }

    [Theory]
    [InlineData('=', false)]
    [InlineData('+', false)]
    [InlineData('=', true)]
    public void Maximize_key_toggles_the_output_over_the_whole_area_and_restores_it(char ch, bool shift)
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneHeader listHeader = Field<PaneHeader>(controller, "_listHeader");
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            PaneHeader detailsHeader = Field<PaneHeader>(controller, "_detailsHeader");
            DetailsView details = Field<DetailsView>(controller, "_details");
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView output = Field<OutputView>(controller, "_output");
            CommandListView listView = Field<CommandListView>(controller, "_list");
            listView.SetFocus();
            app.LayoutAndDraw();
            Assert.True(listView.HasFocus);
            Rectangle normalHeader = header.Frame;
            Rectangle normalOutput = output.Frame;

            Key key = shift ? ((Key)ch).WithShift : (Key)ch;
            Assert.True(controller.OnGlobalKey(key));
            app.LayoutAndDraw();

            Assert.Equal(new Rectangle(0, 0, Width, 1), header.Frame);
            Assert.Equal(new Rectangle(0, 1, Width, Height - 3), output.Frame);
            Assert.False(listView.Visible);
            Assert.False(listHeader.Visible);
            Assert.False(divider.Visible);
            Assert.False(detailsHeader.Visible);
            Assert.False(details.Visible);
            Assert.True(output.HasFocus, "Focus must leave the hidden list.");
            Assert.False(listView.HasFocus);

            Assert.True(controller.OnGlobalKey(key));
            app.LayoutAndDraw();

            Assert.True(listView.Visible);
            Assert.True(listHeader.Visible);
            Assert.True(divider.Visible);
            Assert.True(detailsHeader.Visible);
            Assert.True(details.Visible);
            Assert.Equal(normalHeader, header.Frame);
            Assert.Equal(normalOutput, output.Frame);
            Assert.True(output.HasFocus, "Restoring keeps the focus where it is.");
        });
    }

    [Fact]
    public void Maximize_from_the_details_moves_focus_to_the_output()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView outputView = Field<OutputView>(controller, "_output");
            DetailsView detailsView = Field<DetailsView>(controller, "_details");
            detailsView.SetFocus();
            app.LayoutAndDraw();
            Assert.True(detailsView.HasFocus);

            controller.OnGlobalKey((Key)'=');
            app.LayoutAndDraw();

            Assert.Equal(new Rectangle(0, 0, Width, 1), header.Frame);
            Assert.Equal(new Rectangle(0, 1, Width, Height - 3), outputView.Frame);
            Assert.True(outputView.HasFocus);
            Assert.False(detailsView.HasFocus);
        });
    }

    [Fact]
    public void Each_header_shows_its_pane_focus_state()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneHeader listHeader = Field<PaneHeader>(controller, "_listHeader");
            PaneHeader detailsHeader = Field<PaneHeader>(controller, "_detailsHeader");
            PaneHeader outputHeader = Field<PaneHeader>(controller, "_outputHeader");
            OutputView outputView = Field<OutputView>(controller, "_output");
            CommandListView listView = Field<CommandListView>(controller, "_list");
            DetailsView detailsView = Field<DetailsView>(controller, "_details");

            listView.SetFocus();
            app.LayoutAndDraw();
            Assert.True(listHeader.PaneFocused);
            Assert.False(detailsHeader.PaneFocused);
            Assert.False(outputHeader.PaneFocused);

            detailsView.SetFocus();
            app.LayoutAndDraw();
            Assert.False(listHeader.PaneFocused);
            Assert.True(detailsHeader.PaneFocused);
            Assert.False(outputHeader.PaneFocused);

            outputView.SetFocus();
            app.LayoutAndDraw();
            Assert.False(listHeader.PaneFocused);
            Assert.False(detailsHeader.PaneFocused);
            Assert.True(outputHeader.PaneFocused);
        });
    }

    [Fact]
    public void While_maximized_tab_and_shift_tab_keep_the_focus_on_the_output()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            DetailsView details = Field<DetailsView>(controller, "_details");
            OutputView outputView = Field<OutputView>(controller, "_output");
            CommandListView listView = Field<CommandListView>(controller, "_list");
            outputView.SetFocus();
            app.LayoutAndDraw();

            // Without maximize, Tab moves on from the output to the list, so the checks below are not vacuous.
            controller.CycleFocusPane(backward: false);
            Assert.True(listView.HasFocus);
            outputView.SetFocus();

            Assert.True(controller.OnGlobalKey((Key)'='));
            app.LayoutAndDraw();

            controller.CycleFocusPane(backward: false);
            Assert.True(outputView.HasFocus);
            controller.CycleFocusPane(backward: true);
            Assert.True(outputView.HasFocus);
            Assert.False(listView.Visible);
            Assert.False(divider.Visible);
            Assert.False(details.Visible);
        });
    }

    [Fact]
    public void Edit_mode_hides_the_output_and_the_panes_fill_the_height_above_the_bottom_rows()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            PaneHeader listHeader = Field<PaneHeader>(controller, "_listHeader");
            CommandListView list = Field<CommandListView>(controller, "_list");
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            PaneHeader detailsHeader = Field<PaneHeader>(controller, "_detailsHeader");
            DetailsView details = Field<DetailsView>(controller, "_details");
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView output = Field<OutputView>(controller, "_output");
            HintsLine hints = Field<HintsLine>(controller, "_hints");
            MessageLine message = Field<MessageLine>(controller, "_messageLine");
            list.SetFocus();
            app.LayoutAndDraw();

            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();

            Assert.Equal(SessionMode.Edit, temp.Session.Mode);
            Assert.Equal(new Rectangle(0, 0, ListWidth, 1), listHeader.Frame);
            Assert.Equal(new Rectangle(0, 1, ListWidth, Height - 3), list.Frame);

            // The divider ends with the last row of the panes, above the message line.
            Assert.Equal(new Rectangle(ListWidth, 0, 1, Height - 2), divider.Frame);
            Assert.Equal(new Rectangle(ListWidth + 1, 0, Width - ListWidth - 1, 1), detailsHeader.Frame);
            Assert.Equal(new Rectangle(ListWidth + 1, 1, Width - ListWidth - 1, Height - 3), details.Frame);
            Assert.False(header.Visible);
            Assert.False(output.Visible);
            Assert.True(hints.Visible);
            Assert.True(message.Visible);
            Assert.Equal(Height - 1, hints.Frame.Y);
            Assert.Equal(Height - 2, message.Frame.Y);
        });
    }

    [Fact]
    public void Edit_mode_panes_stop_above_the_search_bar_while_it_is_open()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            CommandListView list = Field<CommandListView>(controller, "_list");
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            DetailsView details = Field<DetailsView>(controller, "_details");
            SearchBar bar = Field<SearchBar>(controller, "_searchBar");
            list.SetFocus();
            app.LayoutAndDraw();

            Assert.True(controller.OnGlobalKey((Key)'/'));
            app.LayoutAndDraw();
            // Tab-like move of the focus off the find field, so the bar stays open on the list.
            list.SetFocus();
            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();

            Assert.True(bar.Visible);
            Assert.Equal(Height - 4, list.Frame.Height);
            Assert.Equal(Height - 4, details.Frame.Height);
            Assert.Equal(Height - 3, divider.Frame.Height);
            Assert.Equal(Height - 3, bar.Frame.Y);
        });
    }

    [Fact]
    public void Edit_mode_ignores_the_maximize_key_and_keeps_the_layout()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            CommandListView list = Field<CommandListView>(controller, "_list");
            OutputView output = Field<OutputView>(controller, "_output");
            list.SetFocus();
            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();
            Rectangle listFrame = list.Frame;

            Assert.True(controller.OnGlobalKey((Key)'='));
            app.LayoutAndDraw();

            Assert.Equal(listFrame, list.Frame);
            Assert.True(list.Visible);
            Assert.False(output.Visible);
            Assert.True(list.HasFocus);
        });
    }

    [Fact]
    public void Edit_then_run_restores_the_top_row_header_and_output()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            CommandListView list = Field<CommandListView>(controller, "_list");
            DetailsView details = Field<DetailsView>(controller, "_details");
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView output = Field<OutputView>(controller, "_output");
            list.SetFocus();
            app.LayoutAndDraw();
            Rectangle normalList = list.Frame;
            Rectangle normalDetails = details.Frame;
            Rectangle normalDivider = divider.Frame;
            Rectangle normalHeader = header.Frame;
            Rectangle normalOutput = output.Frame;

            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();
            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();

            Assert.Equal(SessionMode.Run, temp.Session.Mode);
            Assert.Equal(normalList, list.Frame);
            Assert.Equal(normalDetails, details.Frame);
            Assert.Equal(normalDivider, divider.Frame);
            Assert.True(header.Visible);
            Assert.True(output.Visible);
            Assert.Equal(normalHeader, header.Frame);
            Assert.Equal(normalOutput, output.Frame);
            Assert.True(list.HasFocus, "Switching back to run mode keeps the focus where it was.");
        });
    }

    [Fact]
    public void Entering_edit_from_maximized_output_restores_the_top_row_and_moves_focus_to_the_list()
    {
        using TempSession temp = TempSession.Sample();

        RunLaidOut(temp, Width, Height, (app, controller) =>
        {
            CommandListView list = Field<CommandListView>(controller, "_list");
            PaneDivider divider = Field<PaneDivider>(controller, "_divider");
            PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
            OutputView output = Field<OutputView>(controller, "_output");
            list.SetFocus();
            Assert.True(controller.OnGlobalKey((Key)'='));
            app.LayoutAndDraw();
            Assert.True(output.HasFocus);

            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();

            Assert.True(list.Visible);
            Assert.True(divider.Visible);
            Assert.True(list.HasFocus);
            Assert.False(output.HasFocus);
            Assert.False(output.Visible);
            Assert.False(header.Visible);
            Assert.Equal(Height - 2, divider.Frame.Height);
        });
    }

    [Fact]
    public async Task Edit_switch_refused_while_a_command_runs_keeps_the_run_layout()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { new CommandSpec { Name = "a", Program = "sleep", Args = { "30" } } } });
        CommandEntry entry = temp.Session.AllEntries.Single();
        Assert.Null(temp.Session.Activate(new[] { entry }));
        try
        {
            RunLaidOut(temp, Width, Height, (app, controller) =>
            {
                PaneDivider divider = Field<PaneDivider>(controller, "_divider");
                DetailsView details = Field<DetailsView>(controller, "_details");
                PaneHeader header = Field<PaneHeader>(controller, "_outputHeader");
                OutputView output = Field<OutputView>(controller, "_output");
                CommandListView list = Field<CommandListView>(controller, "_list");
                list.SetFocus();
                app.LayoutAndDraw();
                Rectangle normalHeader = header.Frame;

                Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
                app.LayoutAndDraw();

                Assert.Equal(SessionMode.Run, temp.Session.Mode);
                Assert.True(output.Visible);
                Assert.True(header.Visible);
                Assert.Equal(normalHeader, header.Frame);
                Assert.Equal(list.Frame.Height, details.Frame.Height);
                Assert.Equal(divider.Frame.Height, list.Frame.Height + 1);
                Assert.Contains("Cannot switch to edit mode", Field<string?>(controller, "_message"));
            });
        }
        finally
        {
            entry.Process.ForceKill();
            await entry.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>Builds the controller at the given size, lays it out and runs <paramref name="check"/> on the UI loop.</summary>
    /// <remarks>
    /// Assertions inside <paramref name="check"/> run on the Terminal.Gui loop. Their failures are rethrown here after the
    /// application stops, so they fail the test as usual.
    /// </remarks>
    private static void RunLaidOut(TempSession temp, int width, int height, Action<IApplication, MainController> check)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        using var controller = new MainController(app, temp.Session, new FakeEditorHost(app));
        controller.Build();

        ExceptionDispatchInfo? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                check(app, controller);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                app.RequestStop(controller.Window);
            }

            return false;
        });
        app.Run(controller.Window);

        failure?.Throw();
    }

    private static T Field<T>(MainController controller, string name) =>
        (T)typeof(MainController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
}
