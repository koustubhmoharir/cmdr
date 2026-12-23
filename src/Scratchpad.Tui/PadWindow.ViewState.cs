using System.Text.Json;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;

namespace Scratchpad.Tui;

internal sealed partial class PadWindow
{
    private sealed record ViewState(int Version, string Kind, JsonElement Cursor, PadPoint Cell, PadPoint Origin);

    internal string CaptureViewState()
    {
        PadCursor cursor = _editor.Cursor;
        return JsonSerializer.Serialize(new ViewState(1, cursor switch
        {
            CanvasCursor => "canvas", EdgeCursor => "edge", OnBlockCursor => "block",
            ItemCursor => "item", GridCursor => "grid", TextCursor => "text", _ => ""
        }, JsonSerializer.SerializeToElement(cursor, cursor.GetType()), _editor.Layout.CursorCell, _view.Origin));
    }

    internal void RestoreViewState(string state)
    {
        if (state is null || state.Length > 16384) return;
        try
        {
            ViewState? saved = JsonSerializer.Deserialize<ViewState>(state);
            if (saved is not { Version: 1 }) return;
            PadCursor? cursor = saved.Kind switch
            {
                "canvas" => saved.Cursor.Deserialize<CanvasCursor>(),
                "edge" => saved.Cursor.Deserialize<EdgeCursor>(),
                "block" => saved.Cursor.Deserialize<OnBlockCursor>(),
                "item" => saved.Cursor.Deserialize<ItemCursor>(),
                "grid" => saved.Cursor.Deserialize<GridCursor>(),
                "text" => saved.Cursor.Deserialize<TextCursor>(),
                _ => null
            };
            if (cursor is null || cursor is TextCursor text && !Enum.IsDefined(text.Place.Kind)) return;
            cursor = cursor switch
            {
                CanvasCursor c => c with { Cell = Limit(c.Cell) },
                EdgeCursor c => c with { Cell = Limit(c.Cell) },
                OnBlockCursor c => c with { Cell = Limit(c.Cell) },
                ContentCursor c => c with { Entry = Limit(c.Entry) },
                _ => cursor
            };
            _editor.MoveTo(cursor, Limit(saved.Cell));
            _view.Origin = Limit(saved.Origin);
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
        catch (InvalidOperationException) { }
    }

    private static PadPoint Limit(PadPoint point) => new(
        Math.Clamp(point.X, -PadLimits.MaxCoordinate, PadLimits.MaxCoordinate),
        Math.Clamp(point.Y, -PadLimits.MaxCoordinate, PadLimits.MaxCoordinate));
}
