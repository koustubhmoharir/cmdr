using System.Globalization;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Csvedit.Tui;

/// <summary>
/// The Layout dialog: the three choices of a file's layout (the delimiter, the lines to skip and the header), and a preview of its first lines.
/// The preview shows the skipped lines dimmed, the header line in bold, and each physical line with its number and its field count split with
/// the chosen delimiter outside quotes. A line inside a quoted multi-line value is a physical line here, as the preview is of the file's lines.
/// OK returns the choices, or refuses them with a message under the field that is wrong; Esc and Cancel return null.
/// </summary>
/// <remarks>
/// The preview reads the file again when the number of lines to skip changes, never more than the skipped lines plus <see cref="PreviewLines"/>.
/// The dialog takes its size from the screen at every layout.
/// </remarks>
internal sealed class LayoutDialog : Dialog<(char Delimiter, int SkipLines, bool HasHeader)?>, IScopedDialog
{
    /// <summary>The lines shown after the skipped lines in the preview.</summary>
    internal const int PreviewLines = 20;

    /// <summary>The largest number of lines to skip.</summary>
    internal const int MaxSkipLines = 1000;

    /// <summary>The message under the lines-to-skip field when its text is not a whole number from 0 to <see cref="MaxSkipLines"/>.</summary>
    internal const string SkipMessage = "Type a number from 0 to 1000.";

    /// <summary>The message under the delimiter when Other is chosen and its field does not hold one character.</summary>
    internal const string OneCharacter = "Type one character.";

    /// <summary>The name of each delimiter choice, in the order of <see cref="Presets"/> and then Other.</summary>
    internal static readonly IReadOnlyList<string> Names = ["Comma", "Tab", "Semicolon", "Pipe", "Other"];

    // The delimiters of the first four choices. Other is the fifth.
    private static readonly char[] Presets = [',', '\t', ';', '|'];
    private const int OtherIndex = 4;

    // The width of the dialog, and the column where the fields start after their captions.
    private const int MaxWidth = 72;
    private const int FieldX = 14;

    // The dim text of a skipped line, as the grid draws its dim cells.
    private static readonly Color DimText = new(0x80, 0x80, 0x80);

    private readonly IApplication _app;
    private readonly string _path;
    private readonly CsvEncoding _encoding;
    private readonly OptionSelector _delimiter;
    private readonly TextField _other;
    private readonly TextField _skip;
    private readonly CheckBox _header;
    private readonly TextLine _delimiterError;
    private readonly TextLine _skipError;
    private readonly PreviewView _preview;

    // The last valid number of lines to skip that the preview was read with, and the preview's lines. -1 before the first read.
    private int _readSkip = -1;
    private IReadOnlyList<CsvLine> _lines = [];
    private string? _readError;

    // Set once the dialog has chosen or cancelled: a key that arrives while it is stopping does not change the result.
    private bool _closing;

    private LayoutDialog(IApplication app, string path, CsvEncoding encoding, (char Delimiter, int SkipLines, bool HasHeader) initial, string? reason)
    {
        _app = app;
        _path = path;
        _encoding = encoding;
        Title = "Layout";
        X = Pos.Center();
        Y = Pos.Center();
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, _app.Screen.Height - 2));

        // The rows of the choices start below the reason, when there is one.
        int top = reason is null ? 0 : 1;
        int presetIndex = Array.IndexOf(Presets, initial.Delimiter);
        _delimiter = new OptionSelector
        {
            X = FieldX,
            Y = top,
            Width = Dim.Fill(),
            Height = 1,
            Orientation = Terminal.Gui.ViewBase.Orientation.Horizontal,
            TabBehavior = TabBehavior.NoStop,
            Labels = Names.ToList(),
            Value = presetIndex >= 0 ? presetIndex : OtherIndex,
        };
        _other = new TextField
        {
            X = FieldX,
            Y = top + 1,
            Width = 3,
            Text = presetIndex >= 0 ? string.Empty : initial.Delimiter.ToString(),
        };
        _skip = new TextField
        {
            X = FieldX,
            Y = top + 2,
            Width = 6,
            Text = Math.Clamp(initial.SkipLines, 0, MaxSkipLines).ToString(CultureInfo.InvariantCulture),
        };
        _header = new CheckBox
        {
            X = 0,
            Y = top + 3,
            Text = "The first row after them is a header",
            Value = initial.HasHeader ? CheckState.Checked : CheckState.UnChecked,
            AssignHotKeys = false,
        };
        // The messages go to the right of their fields, so that a short terminal keeps rows for the preview.
        _delimiterError = new TextLine(string.Empty, error: true) { X = FieldX + 5, Y = top + 1, Width = Dim.Fill(), Height = 1 };
        _skipError = new TextLine(string.Empty, error: true) { X = FieldX + 8, Y = top + 2, Width = Dim.Fill(), Height = 1 };
        _preview = new PreviewView
        {
            X = 0,
            Y = top + 4,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };

        // The reason goes above the choices, in the error colour.
        var views = new List<View>();
        if (reason is not null)
        {
            views.Add(new TextLine(reason, error: true) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 });
        }

        views.Add(new Label { X = 0, Y = top, Text = "Delimiter" });
        views.Add(_delimiter);
        views.Add(new Label { X = 0, Y = top + 1, Text = "Character" });
        views.Add(_other);
        views.Add(_delimiterError);
        views.Add(new Label { X = 0, Y = top + 2, Text = "Lines to skip" });
        views.Add(_skip);
        views.Add(_skipError);
        views.Add(_header);
        views.Add(_preview);
        Add(views.ToArray());

        // The keys of the dialog go to its fields and buttons as they are, with no letter as a hotkey: a letter typed in a field reaches the field.
        AssignHotKeys = false;
        _delimiter.AssignHotKeys = false;

        _delimiter.ValueChanged += (_, _) => Refresh();
        _other.ValueChanged += (_, _) => Refresh();
        _skip.ValueChanged += (_, _) => Refresh();
        _header.ValueChanged += (_, _) => Refresh();

        // Buttons in the order OK, Cancel. Terminal.Gui makes the last button the default, so OK is made the default after the others are added.
        var ok = new Button { Text = "OK" };
        var cancel = new Button { Text = "Cancel" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(ok);
        AddButton(cancel);
        ok.IsDefault = true;
        cancel.IsDefault = false;

        Refresh();
        _delimiter.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The delimiter choices, for the tests: the index into <see cref="Names"/>.</summary>
    internal OptionSelector DelimiterChoice => _delimiter;

    /// <summary>The field of the delimiter Other, for the tests.</summary>
    internal TextField OtherField => _other;

    /// <summary>The field of the lines to skip, for the tests.</summary>
    internal TextField SkipField => _skip;

    /// <summary>The header check box, for the tests.</summary>
    internal CheckBox HeaderBox => _header;

    /// <summary>The message under the delimiter, empty when there is none, for the tests.</summary>
    internal string DelimiterMessage => _delimiterError.Message;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab), and calls <paramref name="done"/> with the choices, or null when it was
    /// cancelled. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="path">The file: its first lines are read for the preview.</param>
    /// <param name="encoding">The file's encoding, which decides the lines and the delimiters allowed.</param>
    /// <param name="initial">The choices the dialog starts with. The lines to skip are clamped to 0 to 1000.</param>
    /// <param name="reason">The reason the layout is asked for, shown above the choices in the error colour; null for none.</param>
    /// <param name="done">Receives the choices, or null when cancelled.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="from"/> is <c>null</c>.</exception>
    public static void Show(
        IApplication app,
        View? from,
        string path,
        CsvEncoding encoding,
        (char Delimiter, int SkipLines, bool HasHeader) initial,
        string? reason,
        Action<(char Delimiter, int SkipLines, bool HasHeader)?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(done);

        DialogScope.Show(app, from, new LayoutDialog(app, path, encoding, initial, reason), dialog => done(dialog.Result));
    }

    /// <summary>
    /// Shows the dialog application-modally and returns the choices, or null when it was cancelled. For the open of a file, which asks before its
    /// tab exists, so the answer is needed at once.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="path">The file: its first lines are read for the preview.</param>
    /// <param name="encoding">The file's encoding, which decides the lines and the delimiters allowed.</param>
    /// <param name="initial">The choices the dialog starts with. The lines to skip are clamped to 0 to 1000.</param>
    /// <param name="reason">The reason the layout is asked for, shown above the choices in the error colour; null for none.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static (char Delimiter, int SkipLines, bool HasHeader)? Show(
        IApplication app,
        string path,
        CsvEncoding encoding,
        (char Delimiter, int SkipLines, bool HasHeader) initial,
        string? reason)
    {
        (char Delimiter, int SkipLines, bool HasHeader)? result = null;
        Show(app, null, path, encoding, initial, reason, chosen => result = chosen);
        return result;
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>Esc cancels, as Cancel does.</summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>OK, or Enter in a field: the choices are checked, and the dialog closes only when they are valid.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        Accept();
        return true;
    }

    // The choices, checked. A wrong one keeps the dialog open, with its message under its field.
    private void Accept()
    {
        if (_closing)
        {
            return;
        }

        char? delimiter = DelimiterOf(out string? delimiterProblem);
        int? skip = SkipOf(out string? skipProblem);
        _delimiterError.Message = delimiterProblem ?? string.Empty;
        _skipError.Message = skipProblem ?? string.Empty;
        if (delimiter is not { } chosen || skip is not { } lines)
        {
            return;
        }

        Result = (chosen, lines, _header.Value == CheckState.Checked);
        Stop();
    }

    private void Cancel()
    {
        if (_closing)
        {
            return;
        }

        Result = null;
        Stop();
    }

    private void Stop()
    {
        _closing = true;
        RequestStop();
    }

    // The preview and the messages follow the choices: the file is read again only when the number of lines to skip changes.
    private void Refresh()
    {
        _other.Enabled = _delimiter.Value == OtherIndex;
        char? delimiter = DelimiterOf(out string? delimiterProblem);
        int? skip = SkipOf(out string? skipProblem);
        _delimiterError.Message = delimiterProblem ?? string.Empty;
        _skipError.Message = skipProblem ?? string.Empty;

        if (skip is { } lines && lines != _readSkip)
        {
            ReadPreview(lines);
        }

        _preview.Show(_lines, _readError, _readSkip, _header.Value == CheckState.Checked, delimiter);
    }

    // Reads the first skipped lines and PreviewLines lines after them. A file that cannot be read shows the reason in the preview.
    private void ReadPreview(int skip)
    {
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            _lines = CsvFile.ReadLines(stream, _encoding, 0, skip + PreviewLines, CsvLayout.Limits);
            _readError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lines = [];
            _readError = $"The file cannot be read: {ex.Message}";
        }

        _readSkip = skip;
    }

    // The delimiter of the choice: a preset, or the character of Other. Null with the problem when Other does not hold a usable character.
    private char? DelimiterOf(out string? problem)
    {
        int index = _delimiter.Value ?? 0;
        if (index >= 0 && index < Presets.Length)
        {
            problem = null;
            return Presets[index];
        }

        string text = _other.Text;
        if (text.Length != 1)
        {
            problem = OneCharacter;
            return null;
        }

        problem = LayoutBuilder.DelimiterProblem(text[0], _encoding);
        return problem is null ? text[0] : null;
    }

    // The lines to skip: a whole number from 0 to MaxSkipLines. Null with the message when it is not.
    private int? SkipOf(out string? problem)
    {
        string text = _skip.Text.Trim();
        if (text.Length > 0
            && text.All(char.IsAsciiDigit)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int lines)
            && lines <= MaxSkipLines)
        {
            problem = null;
            return lines;
        }

        problem = SkipMessage;
        return null;
    }

    /// <summary>
    /// One line of text, drawn on the dialog's background: in the error colour when it is an error, else in the normal colour. Empty text draws
    /// nothing.
    /// </summary>
    private sealed class TextLine : View
    {
        private string _message;

        public TextLine(string message, bool error)
        {
            _message = message;
            IsError = error;
            CanFocus = false;
        }

        /// <summary>Whether the text is an error (drawn in the error colour).</summary>
        public bool IsError { get; }

        /// <summary>The text shown.</summary>
        public string Message
        {
            get => _message;
            set
            {
                if (_message == value)
                {
                    return;
                }

                _message = value;
                SetNeedsDraw();
            }
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            Attribute attribute = IsError ? new Attribute(StatusColors.Error, normal.Background) : normal;
            Move(0, 0);
            SetAttribute(attribute);
            AddStr(TextWidth.Fit(Message, Math.Max(0, Viewport.Width)));
            return true;
        }
    }

    /// <summary>
    /// The preview: one row per physical line, with its number, its text (control characters as the grid shows them) and the field count of the
    /// line on the right. The skipped lines are dim and the header line is bold. Up, Down, Page Up, Page Down, Home and End scroll it.
    /// </summary>
    private sealed class PreviewView : View
    {
        private IReadOnlyList<CsvLine> _lines = [];
        private string? _error;
        private int _skip;
        private bool _hasHeader;
        private char? _delimiter;

        public PreviewView()
        {
            CanFocus = true;
            ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
            SetContentSize(new System.Drawing.Size(1, 1));
        }

        /// <summary>Shows the lines, with the layout they are drawn with.</summary>
        /// <param name="lines">The physical lines from the start of the file.</param>
        /// <param name="error">The reason the file cannot be read, shown instead of the lines; null when it can.</param>
        /// <param name="skip">The number of lines skipped (dimmed).</param>
        /// <param name="hasHeader">Whether the line after the skipped ones is a header (bold).</param>
        /// <param name="delimiter">The delimiter to count the fields with, or null when it is not usable (no counts shown).</param>
        public void Show(IReadOnlyList<CsvLine> lines, string? error, int skip, bool hasHeader, char? delimiter)
        {
            _lines = lines;
            _error = error;
            _skip = Math.Max(0, skip);
            _hasHeader = hasHeader;
            _delimiter = delimiter;
            SetContentSize(new System.Drawing.Size(1, Math.Max(1, lines.Count)));
            SetNeedsDraw();
        }

        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            int page = Math.Max(1, Viewport.Height);
            if (key == Key.CursorUp)
            {
                Scroll(-1);
            }
            else if (key == Key.CursorDown)
            {
                Scroll(1);
            }
            else if (key == Key.PageUp)
            {
                Scroll(-page);
            }
            else if (key == Key.PageDown)
            {
                Scroll(page);
            }
            else if (key == Key.Home)
            {
                Scroll(-_lines.Count);
            }
            else if (key == Key.End)
            {
                Scroll(_lines.Count);
            }
            else
            {
                return base.OnKeyDown(key);
            }

            return true;
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            int width = Viewport.Width;
            if (width <= 0 || Viewport.Height <= 0)
            {
                return true;
            }

            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            var dim = new Attribute(DimText, normal.Background);
            var header = new Attribute(AppLook.ColumnHeader(normal.Background, App?.Driver?.DefaultAttribute), normal.Background, TextStyle.Bold);
            int numberWidth = Math.Max(1, _lines.Count.ToString(CultureInfo.InvariantCulture).Length);

            for (int row = 0; row < Viewport.Height; row++)
            {
                int index = Viewport.Y + row;
                Move(0, row);
                if (_lines.Count == 0 && index == 0 && _error is not null)
                {
                    SetAttribute(normal);
                    AddStr(TextWidth.Fit(_error, width));
                    continue;
                }

                if (index >= _lines.Count)
                {
                    SetAttribute(normal);
                    AddStr(new string(' ', width));
                    continue;
                }

                SetAttribute(index < _skip ? dim : _hasHeader && index == _skip ? header : normal);
                AddStr(TextWidth.Fit(Describe(index, numberWidth, width), width));
            }

            return true;
        }

        // The row of a line: its number, its text, and the field count right-aligned, within the width.
        private string Describe(int index, int numberWidth, int width)
        {
            string number = (index + 1).ToString(CultureInfo.InvariantCulture).PadLeft(numberWidth);
            string text = CsvGridData.Display(_lines[index].Text);
            string count = _delimiter is { } delimiter ? FieldCount(FieldsOf(_lines[index].Text, delimiter)) : string.Empty;
            int countWidth = TextWidth.Columns(count);
            string left = count.Length == 0
                ? TextWidth.Truncate(number + " " + text, width)
                : TextWidth.Truncate(number + " " + text, Math.Max(0, width - countWidth - 1));
            int gap = Math.Max(0, width - TextWidth.Columns(left) - countWidth);
            return left + new string(' ', gap) + count;
        }

        // The fields of a line: its delimiters outside quotes, plus one. The quote toggles, as the reader's quoting does.
        private static int FieldsOf(string text, char delimiter)
        {
            int delimiters = 0;
            bool quoted = false;
            foreach (char c in text)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (!quoted && c == delimiter)
                {
                    delimiters++;
                }
            }

            return delimiters + 1;
        }

        private static string FieldCount(int fields) => fields == 1 ? "1 field" : $"{fields} fields";

        private void Scroll(int delta)
        {
            int height = Math.Max(1, Viewport.Height);
            int y = Math.Clamp(Viewport.Y + delta, 0, Math.Max(0, _lines.Count - height));
            if (y != Viewport.Y)
            {
                Viewport = Viewport with { Y = y };
            }

            SetNeedsDraw();
        }
    }
}
