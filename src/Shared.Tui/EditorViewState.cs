namespace Shared.Tui;

/// <summary>Captures and restores the persistent visual position of an editor.</summary>
public interface IEditorViewState
{
    /// <summary>Returns versioned JSON containing only position and display choices. Called on the UI
    /// thread while the tab is active, so capture must be quick and must not perform I/O.</summary>
    string CaptureViewState();

    /// <summary>Called before first activation. Ignore invalid data and retain any pending position
    /// until the editor has a layout and its data is available, or the user navigates.</summary>
    void RestoreViewState(string state);
}
