using System.Text;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>One-line Find editor above a list. The owner controls the results and their selection.</summary>
public sealed class ListFindRow : View
{
    public TextField Field { get; }

    public ListFindRow(Action<string> search, Func<Key, bool>? fieldKey = null)
    {
        X = 0;
        Y = 1;
        Width = Dim.Fill();
        Height = 1;
        Visible = false;
        CanFocus = true;
        Field = new FindField(fieldKey) { X = 6, Width = Dim.Fill(), Height = 1, Autocomplete = null };
        TextFieldCopy.SendToTerminal(Field);
        Add(new Label { Width = 6, Height = 1, Text = "Find: " }, Field);
        Field.ValueChanged += (_, e) =>
        {
            // Owners also change the text while hiding or restoring a search.
            if (Visible) search(e.NewValue ?? string.Empty);
        };
    }

    /// <summary>Clear in place, leaving focus where it was. Only an empty search closes.</summary>
    public void Escape(Action close)
    {
        if (Field.Text.Length > 0) Field.Text = string.Empty;
        else close();
    }

    /// <summary>Up from the first result resumes editing without selecting the whole query.</summary>
    public static void ResumeEditing(TextField field)
    {
        int caret = field.InsertionPoint;
        field.SetFocus();
        field.ClearAllSelection();
        field.InsertionPoint = caret;
    }

    /// <summary>Route typing and Backspace from the results after the list handles its own shortcuts.</summary>
    public bool EditFromList(Key key)
    {
        if (key == Key.Backspace || key == Key.Backspace.WithShift)
        {
            string text = Field.Text;
            if (text.Length > 0) Field.Text = text[..^(text.Length > 1 && char.IsLowSurrogate(text[^1]) ? 2 : 1)];
            return true;
        }

        Rune rune = key.AsRune;
        if (key.IsCtrl || key.IsAlt || rune == default || Rune.IsControl(rune) || rune == new Rune(' ')) return false;
        Field.SetFocus();
        Field.Text += rune.ToString();
        Field.MoveEnd();
        return true;
    }

    private sealed class FindField(Func<Key, bool>? fieldKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => fieldKey?.Invoke(key) == true || base.OnKeyDown(key);
    }
}
