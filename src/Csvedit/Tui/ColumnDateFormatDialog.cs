using Csvedit.Core.Formulas;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>Asks for an invariant custom .NET date format, keeping invalid input open for correction.</summary>
internal sealed class ColumnDateFormatDialog : Dialog<string?>
{
    private readonly IApplication _app;
    private readonly bool _withTime;
    private readonly TextField _field;
    private readonly Label _error;
    private bool _closing;

    private ColumnDateFormatDialog(IApplication app, bool withTime, string initial)
    {
        _app = app;
        _withTime = withTime;
        Title = withTime ? "DateTime format" : "Date format";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(60, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(7, _app.Screen.Height)));
        var hint = new Label
        {
            Text = withTime ? "Example: yyyy-MM-dd HH:mm:ss" : "Examples: dd/MM/yyyy, MM/dd/yyyy",
            X = 0, Y = 0, Width = Dim.Fill(),
        };
        _field = new FormatField(OnFieldKey) { X = 0, Y = 1, Width = Dim.Fill(), Text = initial };
        _error = new Label { X = 0, Y = 2, Width = Dim.Fill(), Text = string.Empty };
        _field.SelectAll();
        _field.ValueChanged += (_, _) => _error.Text = string.Empty;
        Add(hint, _field, _error);
        _field.SetFocus();
    }

    internal static string? Ask(IApplication app, bool withTime, string initial)
    {
        using var dialog = new ColumnDateFormatDialog(app, withTime, initial);
        app.Run(dialog);
        return dialog.Result;
    }

    protected override bool OnKeyDown(Key key) => OnFieldKey(key) || base.OnKeyDown(key);

    private bool OnFieldKey(Key key)
    {
        if (key == Key.Esc)
        {
            Stop();
            return true;
        }

        if (key == Key.Enter)
        {
            if (!_closing && CsvDateFormat.IsValid(_field.Text, _withTime))
            {
                Result = _field.Text;
                Stop();
            }
            else if (!_closing)
            {
                _error.Text = "Enter a valid custom date format.";
            }

            return true;
        }

        return false;
    }

    private void Stop()
    {
        if (!_closing)
        {
            _closing = true;
            _app.RequestStop(this);
        }
    }

    private sealed class FormatField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }
}
