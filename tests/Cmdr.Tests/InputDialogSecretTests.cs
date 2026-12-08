using System.Reflection;
using Cmdr.Tui;
using Shared.Processes;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace Cmdr.Tests;

/// <summary>The hidden inputs of the input dialog: masked, and their text cannot be copied or cut out.</summary>
[Collection("Terminal GUI")]
public sealed class InputDialogSecretTests
{
    [Fact]
    public void Only_hidden_inputs_are_masked()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = CreateDialog(
            app,
            new[] { new InputRequest("TOKEN", false, Hidden: true), new InputRequest("NAME", false) });

        TextField[] fields = FieldsOf(dialog);

        Assert.True(fields[0].Secret);
        Assert.False(fields[1].Secret);
    }

    [Fact]
    public void The_text_of_a_hidden_input_cannot_be_copied_or_cut()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = CreateDialog(app, new[] { new InputRequest("TOKEN", false, Hidden: true) });
        TextField field = FieldsOf(dialog)[0];
        field.Text = "hunter2";
        field.SelectAll();

        Assert.False(field.Copy());
        Assert.Null(field.SelectedText);
        field.Cut();
        Assert.Equal("hunter2", field.Text);
    }

    [Fact]
    public void The_text_of_a_visible_input_can_be_copied()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = CreateDialog(app, new[] { new InputRequest("NAME", false) });
        TextField field = FieldsOf(dialog)[0];
        field.Text = "visible";
        field.SelectAll();

        Assert.True(field.Copy());
        Assert.Equal("visible", field.SelectedText);
    }

    private static InputDialog CreateDialog(IApplication app, IReadOnlyList<InputRequest> requests)
    {
        ConstructorInfo constructor = typeof(InputDialog).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (InputDialog)constructor.Invoke(new object[] { app, "test", requests, null! });
    }

    private static TextField[] FieldsOf(InputDialog dialog)
    {
        FieldInfo field = typeof(InputDialog).GetField("_fields", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (TextField[])field.GetValue(dialog)!;
    }
}
