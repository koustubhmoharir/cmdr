using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>A session for a tab that owns no file: nothing to save, and nothing that keeps it open. <see cref="Path"/> supplies a display label only.</summary>
public abstract class ToolSession : IEditorSession
{
    /// <summary>Whether the session is disposed, which work that ends later checks.</summary>
    protected bool Disposed { get; private set; }

    /// <inheritdoc/>
    public abstract View View { get; }

    /// <inheritdoc/>
    public abstract string Path { get; }

    /// <inheritdoc/>
    public event Action? Changed;

    /// <summary>Tells the host that <see cref="Path"/> has changed.</summary>
    protected void Relabel() => Changed?.Invoke();

    /// <inheritdoc/>
    public bool IsDirty => false;

    /// <inheritdoc/>
    public bool IsBusy => false;

    /// <inheritdoc/>
    public long Revision => 0;

    /// <inheritdoc/>
    public string? LossWarning => null;

    /// <inheritdoc/>
    public bool PrepareToLeave() => true;

    /// <inheritdoc/>
    public virtual void Activate() { }

    /// <inheritdoc/>
    public virtual void Deactivate() { }

    /// <inheritdoc/>
    public void Save(Action<bool> completed) => completed(false);

    /// <inheritdoc/>
    public virtual void Dispose()
    {
        Disposed = true;
        DisposeView();
    }

    /// <summary>Disposes the view, or what owns it.</summary>
    protected virtual void DisposeView() => View.Dispose();
}
