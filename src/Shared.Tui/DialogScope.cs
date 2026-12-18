using System.Runtime.CompilerServices;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// A tab's dialog scope. A dialog shown in the scope of a tab's content is hosted in a layer inside the tab's root instead of being run
/// application-modally, so the other tabs stay switchable while it is open, and it is modal only within its own tab. The root is the
/// scope's view; a dialog's layer is the root's last subview (<see cref="DialogLayer"/>).
/// </summary>
/// <remarks>
/// <para>
/// Use <see cref="Show{TDialog}"/> to show a dialog from a tab's content. When no scope is usable (the tab is hidden or disabled, the
/// workspace is closing, or no scope was marked), the dialog is run application-modally as before, so callers do not need two paths.
/// </para>
/// <para>
/// Every member is UI-thread only: the application's loop calls the callbacks and the deferred teardown.
/// </para>
/// </remarks>
public sealed class DialogScope
{
    private static readonly ConditionalWeakTable<View, DialogScope> Scopes = [];

    // Every dialog ever hosted, open or torn down. A torn-down dialog still maps here, so a second Stop is a no-op.
    private static readonly ConditionalWeakTable<View, Hosted> Hosts = [];

    private readonly View _root;
    private readonly List<Hosted> _open = [];
    private bool _subscribed;
    private bool _cancelling;

    private DialogScope(View root)
    {
        _root = root;
    }

    /// <summary>One hosted dialog: its layer, the focus to restore after it closes, and the callback to run then.</summary>
    private sealed class Hosted
    {
        public Hosted(DialogScope scope, IApplication app, Runnable dialog, DialogLayer layer, View? remembered, Action<Runnable> closed)
        {
            Scope = scope;
            App = app;
            Dialog = dialog;
            Layer = layer;
            Remembered = remembered;
            Closed = closed;
        }

        public DialogScope Scope { get; }

        public IApplication App { get; }

        public Runnable Dialog { get; }

        public DialogLayer Layer { get; }

        // The deepest focused view of the root when the dialog was shown: focus goes back there when it closes.
        public View? Remembered { get; }

        public Action<Runnable> Closed { get; }

        // Set by the first Stop. Later Stops of the same dialog do nothing.
        public bool Stopping { get; set; }

        public bool TornDown { get; set; }
    }

    /// <summary>
    /// Makes <paramref name="root"/> a dialog scope, the tab whose content's dialogs are hosted in it. Idempotent: marking a view again
    /// returns its scope. UI-thread only.
    /// </summary>
    /// <param name="root">The tab's root view. It must be attached to the application when a dialog is shown in it.</param>
    /// <returns>The scope of <paramref name="root"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is <c>null</c>.</exception>
    public static DialogScope Mark(View root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return Scopes.GetValue(root, r => new DialogScope(r));
    }

    /// <summary>
    /// The scope of the nearest marked view among <paramref name="view"/> and its superviews, or <c>null</c> when there is none.
    /// UI-thread only.
    /// </summary>
    /// <param name="view">The view to start from, such as a tab's content. May be <c>null</c>.</param>
    public static DialogScope? Of(View? view)
    {
        for (View? v = view; v is not null; v = v.SuperView)
        {
            if (Scopes.TryGetValue(v, out DialogScope? scope))
            {
                return scope;
            }
        }

        return null;
    }

    /// <summary>
    /// Shows a dialog in the scope of <paramref name="from"/> when that scope is usable: the dialog is hosted in a layer of the tab and
    /// <paramref name="closed"/> runs when it closes. Otherwise the dialog is run application-modally with <c>app.Run</c> and
    /// <paramref name="closed"/> runs after it returns. In both cases the dialog is disposed after <paramref name="closed"/> returns,
    /// also when it throws. The dialog keeps its own position and size. UI-thread only.
    /// </summary>
    /// <typeparam name="TDialog">The dialog type. It must override <c>RequestStop</c> through <see cref="Stop"/>.</typeparam>
    /// <param name="app">The application, used to run the dialog when no scope is usable.</param>
    /// <param name="from">The view that opens the dialog, such as the tab's content. May be <c>null</c>.</param>
    /// <param name="dialog">The dialog to show. Show owns it from here on.</param>
    /// <param name="closed">Receives the dialog when it closes, to read its result.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static void Show<TDialog>(IApplication app, View? from, TDialog dialog, Action<TDialog> closed)
        where TDialog : Runnable, IScopedDialog
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(closed);

        DialogScope? scope = Of(from);
        if (scope is not null && scope.IsUsable())
        {
            scope.Host(app, dialog, d => closed((TDialog)d));
            return;
        }

        try
        {
            app.Run(dialog);
            closed(dialog);
        }
        finally
        {
            dialog.Dispose();
        }
    }

    /// <summary>
    /// Called by a scoped dialog's <c>RequestStop</c> override. When <paramref name="dialog"/> is hosted, its teardown runs (deferred to
    /// the application's loop, or at once while <see cref="CancelAll"/> runs) and the method returns <c>true</c>; the caller must then not
    /// call base. Returns <c>false</c> when the dialog is not hosted, so the caller stops it application-modally. UI-thread only.
    /// </summary>
    /// <param name="dialog">The dialog asked to stop.</param>
    /// <returns><c>true</c> when the dialog is hosted (also for a repeated stop); <c>false</c> when it is not.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dialog"/> is <c>null</c>.</exception>
    public static bool Stop(View dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        if (!Hosts.TryGetValue(dialog, out Hosted? hosted))
        {
            return false;
        }

        if (hosted.Stopping)
        {
            return true;
        }

        hosted.Stopping = true;

        // The stop usually comes from inside the dialog's own Accepting handler, so the layer must not be removed until it returns.
        if (hosted.Scope._cancelling)
        {
            hosted.Scope.Teardown(hosted);
        }
        else
        {
            Defer(hosted.App, () => hosted.Scope.Teardown(hosted));
        }

        return true;
    }

    /// <summary>
    /// Whether this scope has a dialog that is open (hosted and not yet torn down). UI-thread only.
    /// </summary>
    public bool HasOpenDialog => _open.Count > 0;

    /// <summary>
    /// The most recently shown open dialog of this scope, or <c>null</c> when none is open. For tests and application code. UI-thread only.
    /// </summary>
    public View? TopDialog => _open.Count > 0 ? _open[^1].Dialog : null;

    /// <summary>
    /// Cancels every open dialog of this scope, the top one first, as Esc does: each dialog's <c>RequestStop</c> is called without a
    /// result, and its teardown and callback run before this returns. Used when the host closes the tab. UI-thread only.
    /// </summary>
    /// <returns><c>true</c> when no dialog is open afterwards; <c>false</c> when a callback opened another dialog.</returns>
    public bool CancelAll()
    {
        List<Hosted> snapshot = [.. _open];
        snapshot.Reverse();

        _cancelling = true;
        try
        {
            foreach (Hosted hosted in snapshot)
            {
                if (hosted.TornDown)
                {
                    continue;
                }

                hosted.Dialog.RequestStop();

                // A dialog whose override did not reach Stop is torn down here, so the host can dispose the tab.
                if (!hosted.TornDown)
                {
                    hosted.Stopping = true;
                    Teardown(hosted);
                }
            }
        }
        finally
        {
            _cancelling = false;
        }

        return _open.Count == 0;
    }

    // A scope is usable when its root is attached to an application and the root and every superview are visible and enabled.
    // A hidden or disabled tab falls back to application-modal, so a workspace close still gets its dialogs.
    internal bool IsUsable()
    {
        if (_root.App is null)
        {
            return false;
        }

        for (View? v = _root; v is not null; v = v.SuperView)
        {
            if (!v.Visible || !v.Enabled)
            {
                return false;
            }
        }

        return true;
    }

    private void Host(IApplication app, Runnable dialog, Action<Runnable> closed)
    {
        // Remembered before the layer takes focus, so focus can return to the same view when the dialog closes.
        var hosted = new Hosted(this, app, dialog, new DialogLayer(dialog), _root.MostFocused, closed);
        Hosts.AddOrUpdate(dialog, hosted);

        // Added last, so it covers the content and any earlier dialog's layer.
        _root.Add(hosted.Layer);
        hosted.Layer.Add(dialog);
        _open.Add(hosted);
        Subscribe();
        UseNormalTitle(dialog);
        dialog.SetFocus();
    }

    // A hosted dialog is not running, so Terminal.Gui draws its title with the focus attribute, the colour of the focused button. The title of an
    // application-modal dialog is drawn with the normal attribute, so the hosted title takes the normal attributes of the dialog's scheme. The border
    // view draws the title, and it exists once the dialog has a border.
    private static void UseNormalTitle(Runnable dialog)
    {
        if (dialog.Border.View is not { } borderView)
        {
            return;
        }

        borderView.GettingAttributeForRole += (_, args) =>
        {
            Scheme scheme = dialog.GetScheme();
            if (args.Role == VisualRole.Focus)
            {
                args.Result = scheme.Normal;
                args.Handled = true;
            }
            else if (args.Role == VisualRole.HotFocus)
            {
                args.Result = scheme.HotNormal;
                args.Handled = true;
            }
        };
    }

    // Removes the dialog's layer and restores focus, then runs the callback and disposes the dialog. The dialog leaves the open list
    // first, so the focus handler does not pull focus back into it while it is being removed.
    private void Teardown(Hosted hosted)
    {
        if (hosted.TornDown)
        {
            return;
        }

        hosted.TornDown = true;
        _open.Remove(hosted);
        hosted.Layer.Remove(hosted.Dialog);
        _root.Remove(hosted.Layer);
        hosted.Layer.Dispose();
        RestoreFocus(hosted);

        if (_open.Count == 0)
        {
            Unsubscribe();
        }

        try
        {
            hosted.Closed(hosted.Dialog);
        }
        finally
        {
            hosted.Dialog.Dispose();
        }
    }

    private void RestoreFocus(Hosted hosted)
    {
        if (hosted.Remembered is { } remembered && IsInside(remembered, _root) && remembered.CanFocus && remembered.Visible && remembered.Enabled)
        {
            remembered.SetFocus();

            return;
        }

        if (_open.Count > 0)
        {
            _open[^1].Dialog.SetFocus();

            return;
        }

        _root.SetFocus();
    }

    private void Subscribe()
    {
        if (!_subscribed)
        {
            _root.FocusedChanged += OnRootFocusChanged;
            _subscribed = true;
        }
    }

    private void Unsubscribe()
    {
        if (_subscribed)
        {
            _root.FocusedChanged -= OnRootFocusChanged;
            _subscribed = false;
        }
    }

    // Focus moved inside the root but outside the top dialog's layer: bring it back to the dialog. The change is deferred, because
    // focus cannot be set from inside a FocusedChanged handler.
    private void OnRootFocusChanged(object? sender, HasFocusEventArgs e)
    {
        if (_open.Count == 0 || e.NewFocused is not { } newFocused || !IsInside(newFocused, _root))
        {
            return;
        }

        if (IsInside(newFocused, _open[^1].Layer))
        {
            return;
        }

        Defer(_open[^1].App, PullFocusToTopDialog);
    }

    // Runs the action on the application's next pass of its loop. Invoke is not used: on the UI thread with a running top it runs at
    // once, which is inside the Accepting handler or focus change that asked for it.
    private static void Defer(IApplication app, Action action)
    {
        app.AddTimeout(TimeSpan.Zero, () =>
        {
            action();

            return false;
        });
    }

    // Checks again when it runs: the dialog may have closed, or focus may have come back inside.
    private void PullFocusToTopDialog()
    {
        if (_open.Count == 0)
        {
            return;
        }

        Hosted top = _open[^1];
        if (_root.MostFocused is { } focused && IsInside(focused, top.Layer))
        {
            return;
        }

        top.Dialog.SetFocus();
    }

    // True when the view is the ancestor or the view itself, and reaches the ancestor through its superviews.
    private static bool IsInside(View view, View ancestor)
    {
        for (View? v = view; v is not null; v = v.SuperView)
        {
            if (ReferenceEquals(v, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
