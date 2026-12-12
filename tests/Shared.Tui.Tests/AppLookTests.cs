using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests;

/// <summary>
/// The values of the dialog look (<see cref="AppLook.DialogScheme"/>) and the stripe colour. <see cref="AppLook.Apply"/> is not called here: it
/// changes the process-wide scheme and button settings that the other tests share.
/// </summary>
public sealed class AppLookTests
{
    [Fact]
    public void Column_headers_use_the_terminal_background_only_when_the_view_inherits_it()
    {
        var black = new Color(0, 0, 0);
        var white = new Color(255, 255, 255);
        var defaults = new Attribute(black, white);
        Assert.Equal(new Color(0x79, 0x55, 0x0B), AppLook.ColumnHeader(Color.None, defaults));
        Assert.Equal(new Color(0xEB, 0xCB, 0x8B), AppLook.ColumnHeader(black, defaults));
    }

    [Fact]
    public void The_dialog_scheme_has_the_dark_neutral_colours()
    {
        Scheme scheme = AppLook.DialogScheme;

        AssertAttribute(scheme.Normal, 0xD0D0D0, 0x1E1E1E, TextStyle.None);
        AssertAttribute(scheme.HotNormal, 0xFFFFFF, 0x1E1E1E, TextStyle.Underline);
        AssertAttribute(scheme.Focus, 0xFFFFFF, 0x264F78, TextStyle.None);
        AssertAttribute(scheme.HotFocus, 0xFFFFFF, 0x264F78, TextStyle.Underline);
        AssertAttribute(scheme.Editable, 0xE0E0E0, 0x2D2D2D, TextStyle.None);
        AssertAttribute(scheme.ReadOnly, 0xA0A0A0, 0x2D2D2D, TextStyle.None);
        AssertAttribute(scheme.Disabled, 0x707070, 0x1E1E1E, TextStyle.None);
    }

    [Fact]
    public void The_stripe_background_is_the_dark_grey_of_the_odd_rows()
    {
        Assert.Equal(new Color(0x26, 0x26, 0x26), AppLook.StripeBackground);
    }

    [Fact]
    public void A_dialog_has_no_shadow_and_no_margin_without_AppLook_Apply()
    {
        using var dialog = new Dialog();

        Assert.Equal(ShadowStyles.None, Dialog.DefaultShadow);
        Assert.Equal(ShadowStyles.None, Button.DefaultShadow);
        Assert.True(dialog.ShadowStyle is null or ShadowStyles.None);
        Assert.Equal(Thickness.Empty, dialog.Margin.Thickness);
    }

    [Fact]
    public void A_message_box_has_no_shadow_and_no_margin_without_AppLook_Apply()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        Dialog? shown = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnable is not Dialog dialog)
            {
                return true;
            }

            shown = dialog;
            Assert.Equal(Thickness.Empty, dialog.Margin.Thickness);
            Assert.True(dialog.ShadowStyle is null or ShadowStyles.None);
            Assert.All(dialog.Buttons, button => Assert.True(button.ShadowStyle is null or ShadowStyles.None));
            app.RequestStop(dialog);
            return false;
        });

        MessageBox.Query(app, "Title", "Message", "_OK");

        Assert.NotNull(shown);
    }

    private static void AssertAttribute(Attribute attribute, int foreground, int background, TextStyle style)
    {
        Assert.Equal(new Color(foreground >> 16, (foreground >> 8) & 0xFF, foreground & 0xFF), attribute.Foreground);
        Assert.Equal(new Color(background >> 16, (background >> 8) & 0xFF, background & 0xFF), attribute.Background);
        Assert.Equal(style, attribute.Style);
    }
}
