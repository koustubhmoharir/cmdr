using System.Drawing;
using System.Reflection;
using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Views;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>The mode selector of the group dialog: it offers the three modes, and each of them is drawn inside the selector.</summary>
[Collection("Terminal GUI")]
public sealed class GroupModeSelectorTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void Mode_selector_offers_parallel_sequential_and_exclusive_in_that_order()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var dialog = Open(app, temp.Session, GroupMode.Exclusive);

        OptionSelector<GroupMode> mode = Mode(dialog);

        Assert.Equal(new[] { "Parallel", "Sequential", "Exclusive" }, mode.Labels);
        Assert.Equal(GroupMode.Exclusive, mode.Value);
    }

    [Fact]
    public void Every_mode_option_is_drawn_inside_the_mode_selector_on_80_by_24()
    {
        using TempSession temp = TempSession.Sample(SessionMode.Edit);
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var dialog = Open(app, temp.Session, GroupMode.Parallel);

        DialogFit fit = DialogFitProbe.Measure(app, dialog);

        DialogFitProbe.AssertFits(fit);
        (_, Rectangle selector) = fit.Content.Single(content => content.Name.StartsWith("OptionSelector", StringComparison.Ordinal));
        var options = fit.Content.Where(content => content.Name is "check Parallel" or "check Sequential" or "check Exclusive").ToList();
        Assert.Equal(3, options.Count);
        foreach ((string name, Rectangle rect) in options)
        {
            Assert.True(selector.Contains(rect), $"'{name}' at {rect} is outside the mode selector {selector}");
        }
    }

    private static GroupDialog Open(IApplication app, CmdrSession session, GroupMode mode)
    {
        GroupEntry top = session.AllGroups.Single(group => group.Name == "top");
        var initial = new GroupSettings("top", null, mode, "src", null, true, null, null);
        return new GroupDialog(app, session, "Edit group", top, null, initial, (_, _) => null);
    }

    private static OptionSelector<GroupMode> Mode(GroupDialog dialog) =>
        (OptionSelector<GroupMode>)typeof(GroupDialog).GetField("_mode", Members)!.GetValue(dialog)!;
}
