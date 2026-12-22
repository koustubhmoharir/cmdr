namespace Scratchpad.Core.Canvas;

/// <summary>A block with a caption, as the outline lists it.</summary>
/// <param name="Id">The <see cref="PadBlock.Id"/>.</param>
/// <param name="Caption">The caption.</param>
public sealed record PadOutlineEntry(int Id, string Caption);
