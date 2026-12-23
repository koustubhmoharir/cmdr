using Shared.Tui;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests;

/// <summary>The inserting keys as terminals with the kitty keyboard protocol report them.</summary>
public sealed class InsertKeysTests
{
    [Theory]
    [InlineData("\u001b[59;3u", nameof(InsertKeys.Row))]
    [InlineData("\u001b[59;5u", nameof(InsertKeys.Column))]
    [InlineData("\u001b[59;4u", nameof(InsertKeys.RowAbove))]
    [InlineData("\u001b[59;6u", nameof(InsertKeys.ColumnLeft))]
    [InlineData("\u001b[59:58;4u", nameof(InsertKeys.RowAbove))]
    [InlineData("\u001b[59:58;6u", nameof(InsertKeys.ColumnLeft))]
    [InlineData("\u001b[58;5u", nameof(InsertKeys.ColumnLeft))]
    [InlineData("\u001b[44:59;4u", nameof(InsertKeys.Row))]
    [InlineData("\u001b[44:59;6u", nameof(InsertKeys.Column))]
    [InlineData("\u001b[44:59:44;6:1u", nameof(InsertKeys.Column))]
    public void Every_report_of_a_key_is_read_as_that_key(string sequence, string name)
    {
        var expected = (Key)typeof(InsertKeys).GetField(name)!.GetValue(null)!;
        Assert.Equal(expected, InsertKeys.Read(new KittyKeyboardPattern().GetKey(sequence)!));
    }

    [Fact]
    public void Other_keys_stay_as_they_are()
    {
        foreach (Key key in new[] { new Key(';'), new Key(':'), Key.I.WithCtrl, Key.I.WithAlt, new Key(';').WithCtrl.WithAlt, Key.Delete.WithAlt })
        {
            Assert.Same(key, InsertKeys.Read(key));
        }
    }
}
