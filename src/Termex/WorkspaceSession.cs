namespace Termex;

internal sealed record SavedTab(string Id, string? Path, string? Editor, string? State);

internal sealed record WorkspaceSession(string? Active, string? LastBrowser,
    bool Wrap, bool LineNumbers, IReadOnlyList<SavedTab> Tabs, int? ReadingWidth = 100);
