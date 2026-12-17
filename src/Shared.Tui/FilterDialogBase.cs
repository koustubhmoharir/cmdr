using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The frame of a dialog with a filter field: a filter field on the first row, a close mark at the right end of that row, and the dialog's
/// content below. The field has the focus, and its keys go first to <see cref="OnFilterKey"/>, which the derived dialog decides. Esc cancels the
/// dialog from the field and from anywhere else in it. The palette's look is shared here: the frame, the title, the field, the close mark and the
/// padding (see <see cref="SidePadding"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Size.</b> The width is <see cref="DesiredWidth"/> and the height is <see cref="DesiredHeight"/>, each limited to the screen (or to the layer
/// of the tab the dialog is hosted in, see <see cref="DialogScope"/>). Both are read again at every layout. The dialog is centred unless it is
/// anchored (see <see cref="AnchorTo"/>).
/// </para>
/// <para>
/// <b>Padding.</b> A blank column separates the text of the filter and the close mark from each side border (see <see cref="SidePadding"/>).
/// The content is the derived dialog's, and it is as wide as the dialog, so its selection and separators reach both borders.
/// </para>
/// <para>
/// <b>Result.</b> <see cref="Finish"/> ends the dialog with a result, and <see cref="Cancel"/> ends it with none. The first of them to run wins, so
/// a key that arrives while the dialog is stopping does not change the result.
/// </para>
/// </remarks>
/// <typeparam name="TResult">The dialog's result. It is null when the dialog was cancelled.</typeparam>
public abstract class FilterDialogBase<TResult> : Dialog<TResult>, IScopedDialog
{
    /// <summary>The blank columns between the text and the side borders, one on each side.</summary>
    protected const int SidePadding = 2;

    private readonly IApplication _app;
    private readonly TextField _filter;

    // Set once the dialog has chosen or cancelled: a key that arrives while it is stopping does not change the result.
    private bool _closing;

    /// <summary>
    /// Creates the frame. It is not shown until it is run. The derived dialog adds its content and then focuses <see cref="Filter"/>: adding a
    /// focusable view after the field would take the focus from it.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title of the dialog.</param>
    /// <param name="maxWidth">The outer width limit, including the dialog border. The default <see cref="DesiredWidth"/> is this limit.</param>
    /// <exception cref="ArgumentNullException">A reference argument is <c>null</c>.</exception>
    protected FilterDialogBase(IApplication app, string title, int maxWidth)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);

        _app = app;
        WidthLimit = maxWidth;
        Title = title;

        // Sized from the screen at every layout, so that a filter does not resize the dialog.
        Width = Dim.Func(_ => MenuWidth);
        Height = Dim.Func(_ => MenuHeight);

        _filter = new FilterField(this) { X = 1, Y = 0, Width = Dim.Fill(SidePadding) };
        TextFieldCopy.SendToTerminal(_filter);
        Add(new CloseView(Cancel) { X = Pos.AnchorEnd(SidePadding), Y = 0, Width = 1, Height = 1, Text = "X" }, _filter);
        TabRing.Attach(this);
    }

    /// <summary>Outer width limit, including the dialog border.</summary>
    protected int WidthLimit { get; init; }

    /// <summary>
    /// The filter field. The derived dialog subscribes to its text changes, and its keys reach <see cref="OnFilterKey"/> first.
    /// </summary>
    protected internal TextField Filter => _filter;

    /// <summary>
    /// The height the dialog wants, given the height available (the screen's, or the tab's layer). The dialog is limited to the height available.
    /// </summary>
    /// <param name="available">The height available, in rows.</param>
    protected abstract int DesiredHeight(int available);

    /// <summary>
    /// The width the dialog wants, given the width available. The dialog is limited to the width available. The default is the width limit.
    /// </summary>
    /// <param name="available">The width available, in columns.</param>
    protected virtual int DesiredWidth(int available) => WidthLimit;

    /// <summary>
    /// Handles a key that the filter field has the focus for, before the field does. Esc is not passed here: it cancels. Returns true for a key
    /// the dialog handled, which the field then does not see.
    /// </summary>
    /// <param name="key">The key.</param>
    protected abstract bool OnFilterKey(Key key);

    /// <summary>
    /// Whether Esc in the filter field cancels the dialog. The default is true. A dialog that uses Esc for something else in the field's own
    /// keys returns false, and then Esc goes to <see cref="OnFilterKey"/> like any other key of the field.
    /// </summary>
    protected virtual bool CancelOnFilterEsc => true;

    /// <summary>Cancels the dialog: its result is null. Nothing happens once it has chosen or cancelled.</summary>
    protected void Cancel() => Finish(default);

    /// <summary>Ends the dialog with the result. Nothing happens once it has chosen or cancelled.</summary>
    /// <param name="result">The result.</param>
    protected void Finish(TResult? result)
    {
        if (_closing)
        {
            return;
        }

        Result = result;
        _closing = true;
        RequestStop();
    }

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

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>
    /// Positions the dialog relative to an anchor in screen coordinates. Run, the dialog is placed on the screen; hosted in a tab (see
    /// <see cref="DialogScope"/>), it is placed inside its layer, whose origin is not the screen's.
    /// </summary>
    public void AnchorTo(System.Drawing.Rectangle anchor)
    {
        X = Pos.Func(_ => Placed(anchor).X);
        Y = Pos.Func(_ => Placed(anchor).Y);
    }

    // The size limits: the screen, or the layer of the tab the dialog is hosted in (see DialogScope).
    private int AvailableWidth => SuperView?.Viewport.Width ?? _app.Screen.Width;
    private int AvailableHeight => SuperView?.Viewport.Height ?? _app.Screen.Height;
    private int MenuWidth => Math.Clamp(DesiredWidth(AvailableWidth), 1, Math.Max(1, AvailableWidth));
    private int MenuHeight => Math.Clamp(DesiredHeight(AvailableHeight), 1, Math.Max(1, AvailableHeight));

    // The position in the superview's viewport: the anchor is moved into the layer's coordinates and the dialog kept inside it when hosted.
    private System.Drawing.Point Placed(System.Drawing.Rectangle anchor)
    {
        if (SuperView is not { } parent)
        {
            return MenuAnchor.Place(anchor, _app.Screen.Width, _app.Screen.Height, MenuWidth, MenuHeight);
        }

        System.Drawing.Point origin = parent.ViewportToScreen(System.Drawing.Point.Empty);
        var local = new System.Drawing.Rectangle(anchor.X - origin.X, anchor.Y - origin.Y, anchor.Width, anchor.Height);
        return MenuAnchor.Place(local, parent.Viewport.Width, parent.Viewport.Height, MenuWidth, MenuHeight);
    }

    // Enter and the other keys go to the derived dialog; Esc cancels here, so that the field never leaves it, unless the dialog keeps Esc for itself.
    private bool OnFilterFieldKey(Key key)
    {
        if (key == Key.Esc && CancelOnFilterEsc)
        {
            Cancel();
            return true;
        }

        return OnFilterKey(key);
    }

    private sealed class CloseView(Action close) : View
    {
        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) close();
            return true;
        }
    }

    // The filter field, which hands its keys to the dialog before it takes them itself: a TextField would move its caret on Home and End.
    private sealed class FilterField(FilterDialogBase<TResult> owner) : TextField
    {
        protected override bool OnKeyDown(Key key) => owner.OnFilterFieldKey(key) || base.OnKeyDown(key);
    }
}
