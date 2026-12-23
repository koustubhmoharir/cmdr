using Csvedit.Core.Formulas;
using Csvedit.Tui;
using Shared.Tui.Grid;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

[Collection("Terminal GUI")]
public sealed class FormulaAreaTests
{
    private static void Run(Action<IApplication, MainWindow> test)
    {
        using var fixture = new WindowFixture();
        fixture.Run(fixture.Opened("areas.csv", "one,two,three\n1,2,3\n4,5,6\n"), new PostQueue(), null, null, test);
    }

    [Fact]
    public void AltFRemembersBothColumnsAndPreservesTheCurrentRow() => Run((app, window) =>
    {
        void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
        var position = window.Model.Position;
        Press(Key.CursorRight);
        Press(Key.F.WithAlt);
        Assert.Equal(3, position.Column);
        Press(InsertKeys.Column);
        Assert.Equal(4, position.Column);
        Press(Key.CursorDown);
        Press(Key.F.WithAlt);
        Assert.Equal((1, 1), (position.Row, position.Column));
        Assert.Empty(window.Model.Selection.SelectedColumns);
        Press(Key.F.WithAlt);
        Assert.Equal((1, 4), (position.Row, position.Column));
        Press(Key.Tab.WithShift);
        Press(Key.Tab.WithShift);
        Assert.Equal(2, position.Column);
        Press(Key.Tab);
        Assert.Equal(3, position.Column);
        Assert.False(window.Document.IsDirty);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InsertBlankFormulaBlockIsOneUndoStep(bool before) => Run((app, window) =>
    {
        void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
        Press(Key.F.WithAlt);
        Press(InsertKeys.Column);
        Press(Key.CursorLeft.WithShift);
        Press(before ? InsertKeys.ColumnLeft : InsertKeys.Column);
        var set = window.Document.Formulas;
        Assert.Equal<int>(before ? [2, 3, 0, 1] : [0, 1, 2, 3], set.Placements);
        Assert.All(set.Columns, c => Assert.Null(c.FormulaAt(0)));
        Assert.Equal(3, window.Model.Map.FileColumnCount);
        Assert.Equal(before ? 3 : 5, window.Model.Position.Column);
        Assert.Empty(window.Model.Selection.SelectedColumns);
        window.Model.Selection.ToggleColumn(before ? 3 : 5);
        Press(Key.Z.WithCtrl);
        Assert.Equal<int>([0, 1], window.Document.Formulas.Placements);
        Assert.Empty(window.Model.Selection.SelectedColumns);
        Press(Key.Y.WithCtrl);
        Assert.Same(set, window.Document.Formulas);
    });

    [Fact]
    public void DividerClickPinsAndUnpinsAndSelectionsStayInsideEachArea() => Run((app, window) =>
    {
        void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
        void MouseAt(int x, int y, MouseFlags flags = MouseFlags.LeftButtonClicked) =>
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(x, y) });
        Press(Key.F.WithAlt);
        var grid = window.SubViews.OfType<DataGrid>().Single();
        var model = window.Model;
        var screen = TerminalHarness.Snapshot(app, window, WindowFixture.Width, WindowFixture.Height);
        int divider = screen.Text(0).IndexOf('║');
        Assert.True(divider > 0);
        Assert.Equal('║', screen.Text(2)[divider]);
        MouseAt(divider, 0);
        Assert.Equal(divider - 1, model.Position.PinnedSeparatorX);
        MouseAt(divider, 2);
        Assert.NotNull(model.Position.PinnedSeparatorX);
        MouseAt(divider, 0);
        Assert.Null(model.Position.PinnedSeparatorX);
        MouseAt(divider - 2, 0);
        MouseAt(divider + 2, 0);
        Assert.Equal([3], model.Selection.SelectedColumns);
        MouseAt(divider + 2, 0);
        Press(Key.A.WithCtrl);
        Assert.Equal(new GridRange(0, 3, 1, 3), grid.SelectedRange);
        Press(Key.CursorLeft);
        Press(Key.A.WithCtrl);
        Assert.Equal(new GridRange(0, 0, 1, 2), grid.SelectedRange);
        MouseAt(3, 2, MouseFlags.LeftButtonPressed);
        MouseAt(divider + 2, 2, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        MouseAt(divider + 2, 2, MouseFlags.LeftButtonReleased);
        Assert.Equal(new GridRange(0, 0, 0, 2), grid.SelectedRange);
        Press(MainWindow.UndoKey);
        Assert.Null(model.Layout.AreaBoundary);
    });

    [Fact]
    public void DividerKeyboardAndDragControlsPinAndMoveIt() => Run((app, window) =>
    {
        void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
        void MouseAt(int x, int y, MouseFlags flags) =>
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(x, y) });
        Press(Key.F.WithAlt);
        var position = window.Model.Position;
        var screen = TerminalHarness.Snapshot(app, window, WindowFixture.Width, WindowFixture.Height);
        int divider = screen.Text(0).IndexOf('║');
        Assert.True(divider > 0);
        Press(Key.F.WithAlt.WithShift);
        int pinned = Assert.IsType<int>(position.PinnedSeparatorX);
        Assert.Equal('█', TerminalHarness.Snapshot(app, window, WindowFixture.Width, WindowFixture.Height).Text(0)[pinned + 1]);
        Press(Key.CursorRight.WithAlt.WithShift);
        Assert.Equal(pinned + window.Model.Layout.Widths[2] + 3, position.PinnedSeparatorX);
        Press(Key.CursorLeft.WithAlt.WithShift);
        Assert.Equal(pinned, position.PinnedSeparatorX);
        Press(Key.F.WithAlt.WithShift);
        Assert.Null(position.PinnedSeparatorX);

        MouseAt(divider, 0, MouseFlags.LeftButtonPressed);
        MouseAt(divider + 2, 0, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        MouseAt(divider + 2, 0, MouseFlags.LeftButtonReleased);
        Assert.Equal(divider + 1, position.PinnedSeparatorX);
        MouseAt(divider + 2, 0, MouseFlags.LeftButtonClicked);
        Assert.Equal(divider + 1, position.PinnedSeparatorX);
    });

    [Fact]
    public void FreezeClicksOnlyWorkInHeadersAndCanCoexistWithPinnedFormulaArea() => Run((app, window) =>
    {
        void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
        void Click(int x, int y) => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(x, y) });
        Press(Key.F.WithAlt);
        var position = window.Model.Position;
        var screen = TerminalHarness.Snapshot(app, window, WindowFixture.Width, WindowFixture.Height);
        int fileSeparator = screen.Text(0).IndexOf('│');
        int divider = screen.Text(0).IndexOf('║');
        Assert.True(fileSeparator > 0 && divider > fileSeparator);
        Click(fileSeparator, 2);
        Click(divider, 2);
        Assert.Equal(0, position.FrozenColumns);
        Assert.Null(position.PinnedSeparatorX);
        Click(divider, 0);
        int pinned = Assert.IsType<int>(position.PinnedSeparatorX);
        Press(Key.Home);
        Press(Key.Z.WithAlt);
        Assert.Equal(1, position.FrozenColumns);
        Assert.Equal(pinned, position.PinnedSeparatorX);
        screen = TerminalHarness.Snapshot(app, window, WindowFixture.Width, WindowFixture.Height);
        Assert.Equal('█', screen.Text(0)[pinned + 1]);
        Assert.Equal('┃', screen.Text(0)[fileSeparator]);
        Click(fileSeparator, 2);
        Assert.Equal(1, position.FrozenColumns);
        Click(fileSeparator, 0);
        Assert.Equal(0, position.FrozenColumns);
        Assert.Equal(pinned, position.PinnedSeparatorX);
    });
}
