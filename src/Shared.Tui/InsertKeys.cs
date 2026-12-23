using Terminal.Gui.Input;

namespace Shared.Tui;

/// <summary>
/// The keys that insert, the same in every application: Alt is for rows and Ctrl for columns and for a new entry of a list, with Shift before the
/// current one instead of after it. They need a terminal with the kitty keyboard protocol, so each command is in the palette too.
/// </summary>
/// <remarks>
/// A terminal reports the semicolon with Shift as a semicolon or as what Shift makes of it, a colon on many layouts, and on others the
/// semicolon itself is typed with Shift. <see cref="Read"/> gives one key for all of these.
/// </remarks>
public static class InsertKeys
{
    /// <summary>A new row below.</summary>
    public static readonly Key Row = new Key(';').WithAlt;

    /// <summary>A new row above.</summary>
    public static readonly Key RowAbove = new Key(';').WithAlt.WithShift;

    /// <summary>A new column right.</summary>
    public static readonly Key Column = new Key(';').WithCtrl;

    /// <summary>A new column left.</summary>
    public static readonly Key ColumnLeft = new Key(';').WithCtrl.WithShift;

    /// <summary>A new entry of a list, such as a connection.</summary>
    public static readonly Key Entry = Column;

    /// <summary>The key of this class that a pressed key stands for, or else the pressed key.</summary>
    /// <param name="key">The key as the terminal reports it.</param>
    public static Key Read(Key key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (key.IsCtrl == key.IsAlt)
        {
            return key;
        }

        Key bare = key.NoCtrl.NoAlt.NoShift;
        if (bare == new Key(':'))
        {
            return key.IsAlt ? RowAbove : ColumnLeft;
        }

        // Shift was needed for the semicolon itself, so it does not say above or left.
        return key.IsShift && bare == new Key(';') && key.ShiftedKeyCode == new Key(';').KeyCode ? (key.IsAlt ? Row : Column) : key;
    }
}
