using System.Data.Common;
using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

[Collection("Terminal GUI")]
public sealed class AccessViewTests : IDisposable
{
    private readonly IApplication _app = Application.Create();
    public AccessViewTests() { _app.Init("ansi"); _app.Driver!.SetScreenSize(80, 24); }
    public void Dispose() => _app.Dispose();
    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    [Fact]
    public void Filter_navigation_open_and_create_use_original_rows()
    {
        using var window = new Window();
        var view = new FakeList(Context()) { Width = Dim.Fill(), Height = Dim.Fill() };
        window.Add(view);
        var fields = view.SubViews.OfType<TextField>().ToArray();
        var lists = view.SubViews.OfType<ListView>().ToArray();
        var screens = TerminalHarness.RunWindow(_app, window, 80, 24,
            () => fields[0].Text = "ma",
            () => { lists[0].SetFocus(); Press(Key.CursorDown); },
            () => Press(Key.Enter),
            () => Press(InsertKeys.Entry));
        Assert.Contains("detail gamma", ScreenReader.AllText(screens[2]));
        Assert.Equal(2, view.Opened);
        Assert.Equal(1, view.Created);
    }

    [Fact]
    public void Confirmation_defaults_to_no_and_does_not_apply()
    {
        using var window = new Window();
        var view = new FakeList(Context()) { Width = Dim.Fill(), Height = Dim.Fill() };
        window.Add(view);
        using var player = new DialogPlayer(_app, window, [
            PlayerStep.On<Window>(_ => view.ConfirmChange()),
            PlayerStep.Titled("Accounts", d => Press(Key.Enter))]);
        player.Start();
        _app.Run(window);
        player.Finish();
        Assert.False(view.Applied);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("secret", "different")]
    public void Password_rejects_empty_or_mismatch_and_escape_cancels(string password, string confirmation)
    {
        string? result = null;
        using var host = new Window();
        using var player = new DialogPlayer(_app, host, [
            PlayerStep.On<Window>(_ => result = AccessPasswordDialog.Ask(_app, "Password")),
            PlayerStep.On<AccessPasswordDialog>(d => {
                var fields = d.SubViews.OfType<TextField>().ToArray();
                Assert.All(fields, f => Assert.True(f.Secret));
                fields[0].Text = password; fields[1].Text = confirmation;
                d.Buttons.Single(b => b.Text == "OK").InvokeCommand(Command.Accept);
            }),
            PlayerStep.On<AccessPasswordDialog>(d => {
                Assert.Contains(d.SubViews.OfType<Label>(), l => l.Text.Contains("nonempty"));
                Press(Key.Esc);
            })]);
        player.Start(); _app.Run(host); player.Finish();
        Assert.Null(result);
    }

    [Fact]
    public void Password_accepts_matching_nonempty_values()
    {
        string? result = null;
        using var host = new Window();
        using var player = new DialogPlayer(_app, host, [
            PlayerStep.On<Window>(_ => result = AccessPasswordDialog.Ask(_app, "Password")),
            PlayerStep.On<AccessPasswordDialog>(d => {
                var fields = d.SubViews.OfType<TextField>().ToArray();
                fields[0].Text = "secret"; fields[1].Text = "secret";
                Assert.DoesNotContain("secret", ScreenReader.AllText(ScreenReader.Read(_app, 80, 24)));
                d.Buttons.Single(b => b.Text == "OK").InvokeCommand(Command.Accept);
            })]);
        player.Start(); _app.Run(host); player.Finish();
        Assert.Equal("secret", result);
    }

    private BuiltInTabContext Context() => new(_app, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
    private sealed class FakeList : ManagementList
    {
        public int? Opened; public int Created; public bool Applied;
        public FakeList(BuiltInTabContext context) : base(context, "Accounts", "Create") => ShowRows(["magma", "beta", "gamma"], i => "detail " + new[] { "magma", "beta", "gamma" }[i]);
        protected override Task<Action> LoadAsync(DbConnection connection, CancellationToken token) => throw new NotImplementedException();
        protected override void OpenRow(int index) => Opened = index;
        protected override void CreateNew() => Created++;
        public void ConfirmChange() => Change("Proceed?", (_, _) => { Applied = true; return Task.CompletedTask; });
    }
}
