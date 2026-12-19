using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The content find of a pane, the two rows below its path row that take the place of the name find row. The first row has the text searched for,
/// with the <c>Aa</c>, <c>Word</c> and <c>.*</c> toggles. The second has the include and exclude globs of the files, and the <c>Ignored</c> toggle,
/// which includes the files that git ignores. Editing a field or flipping a toggle changes nothing shown: Enter in a field raises
/// <see cref="SearchRequested"/> with the query the area now stands for, and the pane runs the search with it.
/// </summary>
/// <remarks>
/// Tab and Shift+Tab move between the three fields. Enter raises <see cref="SearchRequested"/> and the focus stays in the field, and Down raises
/// <see cref="ListRequested"/>. Alt+C, Alt+W, Alt+R and Alt+I flip the toggles while a field has the focus. Esc and the other keys are the browser's,
/// as they are in the name find row.
/// </remarks>
internal sealed class ContentFindArea : View
{
    // The captions and their widths. The toggles are drawn with one space of padding on each side, so the widths are the padded texts' lengths.
    private const int TextCaptionWidth = 6;
    private const int FilesCaptionWidth = 7;
    private const int NotCaptionWidth = 6;
    private const int CaseWidth = 4;
    private const int WordWidth = 6;
    private const int RegexWidth = 4;
    private const int IgnoredWidth = 9;
    private const int OptionSpacing = 1;
    private const int Gap = 1;

    private readonly AreaField _text;
    private readonly AreaField _include;
    private readonly AreaField _exclude;
    private readonly SearchOptionToggle _caseBox;
    private readonly SearchOptionToggle _wordBox;
    private readonly SearchOptionToggle _regexBox;
    private readonly SearchOptionToggle _ignoredBox;
    private readonly Label _textCaption;
    private readonly Label _filesCaption;
    private readonly Label _notCaption;

    // The field that had the focus last, which the list's Up goes back to. It is the text field until another one has the focus.
    private TextField _lastFocused;

    /// <summary>
    /// Raised by Enter in a field, with the query that the area now stands for. The search runs with it, also when the query is the one searched
    /// before. Raised on the UI thread.
    /// </summary>
    public event Action<ContentQuery>? SearchRequested;

    /// <summary>Raised by Down in a field: the focus should go to the list, which shows the results.</summary>
    public event Action? ListRequested;

    /// <summary>Raised when one of the three fields gains or loses the focus, so that the hints can follow it. Raised on the UI thread.</summary>
    public event Action? FieldFocusChanged;

    /// <summary>Creates the area with empty fields and every toggle off. It is hidden until the pane shows it.</summary>
    public ContentFindArea()
    {
        // The area can take the focus, because its fields cannot take it while it cannot (as the name find row).
        CanFocus = true;
        _text = new AreaField(HandleKey) { X = TextCaptionWidth, Y = 0, Height = 1, Autocomplete = null };
        _include = new AreaField(HandleKey) { X = FilesCaptionWidth, Y = 1, Height = 1, Autocomplete = null };
        _exclude = new AreaField(HandleKey) { X = 0, Y = 1, Height = 1, Autocomplete = null };
        _lastFocused = _text;

        // Ctrl+F is the browser's find, so the fields leave it to the browser rather than moving the caret right as the field binds it.
        foreach (AreaField field in new[] { _text, _include, _exclude })
        {
            field.KeyBindings.Remove(Key.F.WithCtrl);
            field.HasFocusChanged += (_, e) =>
            {
                if (e.NewValue) _lastFocused = field;
                FieldFocusChanged?.Invoke();
            };
        }

        _caseBox = new SearchOptionToggle(" Aa ", CaseWidth) { Y = 0 };
        _wordBox = new SearchOptionToggle(" Word ", WordWidth) { Y = 0 };
        _regexBox = new SearchOptionToggle(" .* ", RegexWidth) { Y = 0 };
        _ignoredBox = new SearchOptionToggle(" Ignored ", IgnoredWidth) { Y = 1 };
        _textCaption = new Label { X = 0, Y = 0, Width = TextCaptionWidth, Height = 1, Text = "Text: ", CanFocus = false };
        _filesCaption = new Label { X = 0, Y = 1, Width = FilesCaptionWidth, Height = 1, Text = "Files: ", CanFocus = false };
        _notCaption = new Label { X = 0, Y = 1, Width = NotCaptionWidth, Height = 1, Text = " Not: ", CanFocus = false };

        Add(_textCaption, _text, _caseBox, _wordBox, _regexBox, _filesCaption, _include, _notCaption, _exclude, _ignoredBox);

        TextFieldCopy.SendToTerminal(_text);
        TextFieldCopy.SendToTerminal(_include);
        TextFieldCopy.SendToTerminal(_exclude);
    }

    /// <summary>The query the area stands for: the text and its toggles, the two globs, and the Ignored toggle.</summary>
    public ContentQuery Query => new(
        new SearchQuery(_text.Text ?? string.Empty, _caseBox.On, _wordBox.On, _regexBox.On),
        _include.Text ?? string.Empty,
        _exclude.Text ?? string.Empty,
        _ignoredBox.On);

    /// <summary>The text searched for, as typed.</summary>
    public string SearchText => _text.Text ?? string.Empty;

    /// <summary>True when one of the three fields has the focus, which is where the keys go while the area is shown.</summary>
    public bool HasFieldFocus => FocusedField is not null;

    /// <summary>The field that has the focus, or null when none of the three has it.</summary>
    public TextField? FocusedField => _text.HasFocus ? _text : _include.HasFocus ? _include : _exclude.HasFocus ? _exclude : null;

    /// <summary>The text field, the one the list's Tab cycle stops at.</summary>
    internal TextField TextField => _text;

    /// <summary>The field that had the focus last: the text field until another one has had it. The list's Up goes back to it.</summary>
    internal TextField LastFocusedField => _lastFocused;

    /// <summary>The include field, for the tests.</summary>
    internal TextField IncludeField => _include;

    /// <summary>The exclude field, for the tests.</summary>
    internal TextField ExcludeField => _exclude;

    /// <summary>The toggles, for the tests: case, whole word, regex and ignored.</summary>
    internal SearchOptionToggle[] Toggles => [_caseBox, _wordBox, _regexBox, _ignoredBox];

    /// <summary>Focuses the text field.</summary>
    public void FocusText() => _text.SetFocus();

    /// <summary>
    /// Lays the parts out for the width. Row one has the caption, the text field and the three toggles at the right end. Row two has the captions and
    /// the two globs sharing the width, and the Ignored toggle at the right end.
    /// </summary>
    protected override void OnViewportChanged(DrawEventArgs e)
    {
        base.OnViewportChanged(e);
        int width = Viewport.Width;

        int caseX = Math.Max(0, width - (CaseWidth + OptionSpacing + WordWidth + OptionSpacing + RegexWidth));
        int wordX = caseX + CaseWidth + OptionSpacing;
        _caseBox.X = caseX;
        _wordBox.X = wordX;
        _regexBox.X = wordX + WordWidth + OptionSpacing;
        _text.X = TextCaptionWidth;
        _text.Width = Math.Max(0, caseX - Gap - TextCaptionWidth);

        int ignoredX = Math.Max(0, width - IgnoredWidth);
        _ignoredBox.X = ignoredX;
        int fieldsEnd = Math.Max(0, ignoredX - Gap);
        int shared = Math.Max(0, fieldsEnd - FilesCaptionWidth - NotCaptionWidth);
        int includeWidth = shared / 2;
        int notX = FilesCaptionWidth + includeWidth;
        int excludeX = notX + NotCaptionWidth;
        _include.X = FilesCaptionWidth;
        _include.Width = includeWidth;
        _notCaption.X = notX;
        _exclude.X = excludeX;
        _exclude.Width = Math.Max(0, fieldsEnd - excludeX);
    }

    /// <summary>
    /// The keys the fields hand to the area before their own handling: Tab and Shift+Tab cycle the fields, Enter raises <see cref="SearchRequested"/>,
    /// Down raises <see cref="ListRequested"/>, and Alt+C, Alt+W, Alt+R and Alt+I flip the toggles. Returns true when the key is handled.
    /// </summary>
    private bool HandleKey(Key key)
    {
        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            Cycle(key == Key.Tab.WithShift ? -1 : 1);
            return true;
        }

        // Enter searches, as the field's text is a pattern to run, not one that changes as it is typed. The focus stays where it is.
        if (key == Key.Enter)
        {
            SearchRequested?.Invoke(Query);
            return true;
        }

        if (key == Key.CursorUp) return true;

        if (key == Key.CursorDown)
        {
            ListRequested?.Invoke();
            return true;
        }

        if (key == Key.C.WithAlt)
        {
            _caseBox.Toggle();
            return true;
        }

        if (key == Key.W.WithAlt)
        {
            _wordBox.Toggle();
            return true;
        }

        if (key == Key.R.WithAlt)
        {
            _regexBox.Toggle();
            return true;
        }

        if (key == Key.I.WithAlt)
        {
            _ignoredBox.Toggle();
            return true;
        }

        return false;
    }

    // Moves the focus to the next field (step 1) or the previous one (step -1): text, include, exclude, and back to text.
    private void Cycle(int step)
    {
        TextField[] fields = [_text, _include, _exclude];
        int index = Array.IndexOf(fields, FocusedField);
        fields[(index + step + fields.Length) % fields.Length].SetFocus();
    }

    /// <summary>
    /// A field of the area. It hands each key to the area before its own handling, so that Tab, Enter, Down and the toggle keys are not taken as
    /// text.
    /// </summary>
    private sealed class AreaField : TextField
    {
        private readonly Func<Key, bool> _handleKey;

        /// <param name="handleKey">Called with every key first. Returns true when the key is handled and the field must not see it.</param>
        public AreaField(Func<Key, bool> handleKey) => _handleKey = handleKey;

        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key) => _handleKey(key) || base.OnKeyDown(key);
    }
}
