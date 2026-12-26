using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

public static partial class ViewEdit
{
    /// <summary>Writes the source described by a deferred block and returns its new insertion point.</summary>
    public static ViewEditResult.Replacement MaterializeBlock(RenderDocument doc, ViewEditResult.Pending pending)
    {
        if (pending.Placement == PendingPlacement.Above && EditSite.Find(doc, pending.Offset) is { } above)
        {
            int at = doc.Blocks[above.BlockIndex].Start;
            return new(at, 0, pending.SourceText + pending.Tail, at + pending.SourceText.Length);
        }

        int below = EditSite.Find(doc, pending.Offset) is { } site
            ? BelowAt(doc, doc.Blocks[site.BlockIndex], pending.Offset) : pending.Offset;
        return new(below, 0, pending.SourceText, below + pending.SourceText.Length);
    }

    /// <summary>Writes a deferred block attached to a preceding replacement.</summary>
    public static ViewEditResult.Replacement MaterializeFollowingBlock(RenderDocument doc, ViewEditResult.Replacement edit)
    {
        if (edit.Then is not { Placement: not PendingPlacement.Inline } pending) return edit;
        string text = string.Concat(doc.Text.AsSpan(0, edit.Start), edit.Text, doc.Text.AsSpan(edit.Start + edit.Length));
        var after = RenderDocument.Parse(text);
        return Combine(doc, edit with { Then = null }, MaterializeBlock(after, pending));
    }

    /// <summary>Escapes text inserted into an empty rendered position.</summary>
    public static string EscapeEmpty(string text, string prefix) => Escaper.Escape(text, prefix, raw: false);
}
