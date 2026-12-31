using System.Text.Json;
using Shared.Core;

namespace Termex;

internal sealed partial class BrowserView
{
    private sealed record PaneState(string Folder, string? Entry, int Row, int Scroll, FolderSortColumn Sort, bool Ascending, string? FileType);
    private sealed record BrowserState(int Version, PaneState[] Panes, int Active);
    internal string? WorkspaceId { get; set; }
    internal string? SavedView { get; set; }

    // Keep the original positions until the panes have actually listed their folders.
    private BrowserState? _pendingSession;
    private bool _sessionLoading;

    internal bool RestoreSession(string? json, string fallback)
    {
        BrowserState? state = null;
        try { if (json != null) state = JsonSerializer.Deserialize<BrowserState>(json); }
        catch (JsonException) { }
        var initial = new PaneState(fallback, null, 0, 0, FolderSortColumn.Name, true, null);
        bool missing = state is not { Version: 1, Panes.Length: 1 or 2 };
        if (missing) state = new(1, [initial], 0);
        PaneState[] panes = state!.Panes;
        for (int i = 0; i < panes.Length; i++)
        {
            if (panes[i]?.Folder is { } path && Path.IsPathFullyQualified(path) && Directory.Exists(path)) continue;
            panes[i] = initial;
            missing = true;
        }
        _pendingSession = state with { Active = Math.Clamp(state.Active, 0, panes.Length - 1) };
        _startFolder = panes[_pendingSession.Active].Folder;
        _active.SetPathText(_startFolder);
        return missing;
    }

    internal string CaptureSession()
    {
        if (_sessionLoading && _panes.All(p => !p.List.IsLoading)) { _sessionLoading = false; _pendingSession = null; }
        // A pane has no folder until its first one has loaded, and an empty one could not be restored.
        BrowserState state = _pendingSession ?? new(1, _activated ? _panes.Select(p =>
            new PaneState(p.Folder.Length > 0 ? p.Folder : _startFolder, p.List.Current?.Name, p.List.SessionRow, p.List.SessionScroll, p.List.SortColumn, p.List.SortAscending, p.FileType?.Name)).ToArray()
            : [new(_startFolder, null, 0, 0, FolderSortColumn.Name, true, null)], _panes.IndexOf(_active));
        return JsonSerializer.Serialize(state);
    }

    private void ActivateSession(BrowserState state)
    {
        _sessionLoading = true;
        for (int i = 0; i < state.Panes.Length; i++)
        {
            BrowserPane pane;
            if (i == 0) pane = _panes[0];
            else { pane = CreatePane(); _panes.Add(pane); Add(pane); LayoutPanes(); }
            PaneState saved = state.Panes[i];
            pane.SetFileType(FileTypes.FirstOrDefault(t => t.Name == saved.FileType));
            pane.List.Sort(Enum.IsDefined(saved.Sort) ? saved.Sort : FolderSortColumn.Name, saved.Ascending);
            pane.List.RestoreSessionPosition(saved.Folder, saved.Entry, saved.Row, saved.Scroll);
            pane.List.Open(saved.Folder);
        }
        MakeActive(_panes[state.Active]);
        UpdateDimming();
    }
}
