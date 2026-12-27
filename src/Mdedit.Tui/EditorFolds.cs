using System.Reflection;
using Mdedit.Core;
using Mdedit.Core.Render;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Document.Folding;

namespace Mdedit.Tui;

/// <summary>
/// The editor's folds and their link to the view's fold state. The editor's <see cref="FoldingManager"/> holds one folding per fold unit (see
/// <see cref="SyntaxFoldingStrategy"/>); the view keeps its folded units as tracked positions. The two agree at the moments that matter:
/// entering edit mode takes the view's state into the foldings, and every change of a folding's state (a gutter click, or a folding moved
/// by an update) gives the view the editor's state.
/// </summary>
/// <remarks>
/// <para>
/// <b>Automatic folding is off.</b> The editor does not run the strategy by itself. A change that may affect the foldings (see
/// <see cref="SyntaxFoldingStrategy.ChangeMayAffectFoldings"/>) raises <see cref="UpdateRequested"/>, and the window runs
/// <see cref="Update"/> later, once per batch of changes. Until then the foldings move with the edits, as the editor keeps them.
/// </para>
/// <para>
/// <b>Markers.</b> A folded unit shows its summary (<c>… 3 lines</c>, as the view does) through <see cref="FoldSummaryTransformer"/>, which the
/// constructor adds to the editor's line transformers. The count is the view's (<see cref="FoldUnit.HiddenLines"/>), which the strategy
/// records in each <see cref="Update"/>; the editor's own count would include a code block's closing fence.
/// </para>
/// <para>
/// <b>Entering.</b> <see cref="Update"/> and then <see cref="TakeViewState"/> make the foldings of the current text, with the folded ones the
/// view has. The view must show the current text (the window renders first), so that its starts are the buffer's.
/// </para>
/// <para>
/// <b>Batches.</b> The editor recomputes its whole layout on every folding change, at a cost of lines × foldings each, so a bulk change of the
/// foldings (<see cref="Update"/>, <see cref="TakeViewState"/>, <see cref="UnfoldHiding"/>) runs through <see cref="Batch"/>, which detaches the
/// editor and lets it react once at the end, when a folding changed.
/// </para>
/// </remarks>
/// <param name="editor">The source editor, whose buffer is the document.</param>
/// <param name="view">The rendered view, which keeps the fold state the editor shares.</param>
/// <param name="syntax">The syntax of the document.</param>
internal sealed class EditorFolds
{
    // The name of the editor's private handler for a folding change. Terminal.Gui.Editor keeps it private; see EditorFoldingChangedHandler.
    private const string EditorFoldingChangedMethodName = "OnFoldingChanged";

    private readonly SourceEditor _editor;
    private readonly RenderedView _view;
    private readonly SyntaxFoldingStrategy _strategy;
    private readonly FoldingManager _manager;

    // The editor's own handler for a folding change, which the editor subscribes when it is given the manager. See EditorFoldingChangedHandler.
    private readonly EventHandler _editorFoldingChanged;

    // True while the foldings are being changed by the window or the strategy, so that the changes are not given to the view one by one.
    private bool _updating;

    // True once a folding changed during the current batch, so that the editor reacts at its end only when there is something to react to.
    private bool _changedInBatch;

    /// <summary>Creates the folds of an editor and links them to a view.</summary>
    /// <param name="editor">The source editor.</param>
    /// <param name="view">The rendered view.</param>
    /// <param name="syntax">The syntax of the document.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Terminal.Gui.Editor no longer has the editor's folding-change handler (see <see cref="EditorFoldingChangedHandler"/>).</exception>
    public EditorFolds(SourceEditor editor, RenderedView view, IDocumentSyntax syntax)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(syntax);

        _strategy = new SyntaxFoldingStrategy(syntax);
        _editor = editor;
        _view = view;
        _manager = new FoldingManager(editor.Buffer);
        editor.AutomaticFolding = false;
        editor.FoldingManager = _manager;
        _editorFoldingChanged = EditorFoldingChangedHandler(editor);
        _manager.FoldingChanged += OnFoldingChanged;
        editor.LineTransformers.Add(new FoldSummaryTransformer(_manager, HiddenLines, () => editor.GetAttributeForRole(VisualRole.Normal)));
        ((IDocument)editor.Buffer).TextChanging += OnTextChanging;
    }

    /// <summary>Raised when a change of the text may add or remove a folding. The window calls <see cref="Update"/> later.</summary>
    public event Action? UpdateRequested;

    /// <summary>Recomputes the foldings from the buffer's text. The folded state of the units whose starts survive is kept.</summary>
    public void Update() => Batch(() => _strategy.UpdateFoldings(_manager, _editor.Buffer));

    /// <summary>
    /// Sets each folding's state from the view's fold state: the folding of a unit is folded when the view has it folded. Called on entering
    /// edit mode, after <see cref="Update"/>.
    /// </summary>
    public void TakeViewState()
    {
        HashSet<int> folded = _view.FoldedStarts.ToHashSet();
        Batch(() =>
        {
            foreach (FoldingSection folding in _manager.AllFoldings)
            {
                if (Anchor(folding) is { } anchor)
                {
                    folding.IsFolded = folded.Contains(anchor.Offset);
                }
            }
        });
    }

    /// <summary>
    /// Gives the view the editor's fold state: the units whose foldings are folded. Called after an update and on leaving edit mode, and by
    /// every change of a folding's state, so that the view shows the same folds.
    /// </summary>
    public void GiveViewState()
    {
        var starts = new List<int>();
        foreach (FoldingSection folding in _manager.AllFoldings)
        {
            if (folding.IsFolded && Anchor(folding) is { } anchor)
            {
                starts.Add(anchor.Offset);
            }
        }

        _view.SetFoldedStarts(starts);
    }

    /// <summary>
    /// Unfolds the foldings that hide an offset, so that a search can select the match there. A folding hides the text after its start, up to
    /// its end.
    /// </summary>
    /// <param name="offset">The offset of the match's start.</param>
    /// <returns>True when a folding was unfolded, so that the lines below it moved.</returns>
    public bool UnfoldHiding(int offset)
    {
        bool unfolded = false;
        Batch(() =>
        {
            foreach (FoldingSection folding in _manager.AllFoldings)
            {
                if (folding.IsFolded && folding.StartOffset < offset && offset <= folding.EndOffset)
                {
                    folding.IsFolded = false;
                    unfolded = true;
                }
            }
        });

        // The batch keeps the view from hearing each unfold, so it is told once, as it would have been by the unfolds one by one.
        if (unfolded)
        {
            GiveViewState();
        }

        return unfolded;
    }

    /// <summary>
    /// Alt+0 in edit mode: unfolds every folding when one is folded, else folds every folding, and gives the view the new state. The batch
    /// keeps the view from hearing each change, so it is told once at the end.
    /// </summary>
    public void ToggleAll()
    {
        bool unfold = _manager.AllFoldings.Any(folding => folding.IsFolded);
        Batch(() =>
        {
            foreach (FoldingSection folding in _manager.AllFoldings)
            {
                folding.IsFolded = !unfold;
            }
        });
        GiveViewState();
    }

    /// <summary>The number of lines the view hides for a folding's unit, or 0 when the folding has no recorded count.</summary>
    /// <param name="folding">A folding of the editor.</param>
    private int HiddenLines(FoldingSection folding) =>
        Anchor(folding) is { } anchor && _strategy.HiddenLines.TryGetValue(anchor, out int lines) ? lines : 0;

    /// <summary>The anchor of a folding's unit (its start, which moves with the edits), or null for a folding without one.</summary>
    private static AnchorOffset? Anchor(FoldingSection folding) =>
        folding.Tag is AnchorOffset { IsDeleted: false } anchor ? anchor : null;

    /// <summary>
    /// Runs a bulk change of the foldings. The editor recomputes its whole layout on every folding change, at a cost of lines × foldings each,
    /// so the editor is detached for the change, and then reacts once, as it does after a single change, when any folding changed. The view
    /// is not given the change one by one (see <see cref="OnFoldingChanged"/>).
    /// </summary>
    /// <param name="change">The change of the foldings.</param>
    private void Batch(Action change)
    {
        _updating = true;
        _changedInBatch = false;
        _manager.FoldingChanged -= _editorFoldingChanged;
        try
        {
            change();
        }
        finally
        {
            _manager.FoldingChanged += _editorFoldingChanged;
            _updating = false;
            if (_changedInBatch)
            {
                _editorFoldingChanged(_manager, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// The editor's own handler for a change of a folding, which Terminal.Gui.Editor keeps private (it recomputes the editor's caches, caret,
    /// gutter and content size). It is found by reflection, so that <see cref="Batch"/> can detach it; removing a delegate that has the same
    /// target and method detaches the subscription. The Mdedit tests fail if the package renames the method.
    /// </summary>
    /// <param name="editor">The editor that was given the manager, and so subscribed its handler.</param>
    /// <returns>A delegate that calls the editor's handler.</returns>
    /// <exception cref="InvalidOperationException">Terminal.Gui.Editor has no method named <see cref="EditorFoldingChangedMethodName"/>.</exception>
    private static EventHandler EditorFoldingChangedHandler(SourceEditor editor)
    {
        MethodInfo method = typeof(Terminal.Gui.Editor.Editor).GetMethod(EditorFoldingChangedMethodName, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"Terminal.Gui.Editor no longer has the method '{EditorFoldingChangedMethodName}' that handles a folding change of the editor.");
        return (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), editor, method);
    }

    /// <summary>A folding changed: unless the change is the window's own update, the view is given the new state.</summary>
    private void OnFoldingChanged(object? sender, EventArgs e)
    {
        if (_updating)
        {
            _changedInBatch = true;
        }
        else
        {
            GiveViewState();
        }
    }

    /// <summary>A change of the buffer: the window is asked to update the foldings when the change may affect them.</summary>
    private void OnTextChanging(object? sender, TextChangeEventArgs args)
    {
        if (SyntaxFoldingStrategy.MayChangeStructure(args.InsertedText.Text, args.RemovedText.Text))
        {
            UpdateRequested?.Invoke();
        }
    }
}
