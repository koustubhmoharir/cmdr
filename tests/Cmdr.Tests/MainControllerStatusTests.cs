using System.Reflection;
using Cmdr.Tui;
using Shared.Tui;
using Terminal.Gui.App;

namespace Cmdr.Tests;

[Collection("Terminal GUI")]
public sealed class MainControllerStatusTests
{
    [Fact]
    public void A_message_leaves_the_hints_and_its_expiry_clears_it()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using TempSession temp = TempSession.Sample();
        using var controller = new MainController(app, temp.Session, new FakeEditorHost(app));
        controller.Build();
        controller.Activate();

        Type type = typeof(MainController);
        MethodInfo tick = type.GetMethod("OnFastTick", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Build caches hints before the rows and focus exist. One tick establishes the stable hints; the message scenario
        // starts from those, so a message that changed the hints would show up as a difference from them.
        tick.Invoke(controller, null);
        (string hintText, string hintRight) = ReadHints(controller);
        tick.Invoke(controller, null);
        Assert.Equal((hintText, hintRight), ReadHints(controller));
        Assert.Null(Field<string?>(controller, "_message"));
        Assert.Equal("^F1 Commands  ^Q Quit", hintRight);

        MethodInfo showMessage = type.GetMethod("ShowMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        showMessage.Invoke(controller, new object[] { "Temporary status", false });
        Assert.Equal("Temporary status", Field<string?>(controller, "_message"));
        Assert.Equal((hintText, hintRight), ReadHints(controller));

        FieldInfo until = type.GetField("_messageUntil", BindingFlags.Instance | BindingFlags.NonPublic)!;
        until.SetValue(controller, DateTimeOffset.UtcNow.AddSeconds(-1));
        tick.Invoke(controller, null);

        // The expired message is gone, and the hints are the ones shown before it.
        Assert.Null(Field<string?>(controller, "_message"));
        Assert.Equal((hintText, hintRight), ReadHints(controller));
    }

    /// <summary>The hint line's left text and its right text, as shown.</summary>
    private static (string Text, string Right) ReadHints(MainController controller)
    {
        HintsLine hints = Field<HintsLine>(controller, "_hints");
        return (hints.Shown.Text, hints.ShownRight.Text);
    }

    private static T Field<T>(MainController controller, string name) =>
        (T)typeof(MainController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
}
