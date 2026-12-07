namespace Csvedit.Core.Document;

/// <summary>A run of document rows: base rows or inserted rows. Pieces are never empty except an open base piece.</summary>
public abstract record Piece;

/// <summary>
/// A run of base rows from <paramref name="FirstRow"/>. When <paramref name="IsOpen"/> is true the run runs to the end of
/// the base (Count is then the number of base rows indexed so far, and grows with the index). The open piece is the one with
/// the highest first row; there is at most one.
/// </summary>
public sealed record BasePiece(int FirstRow, int Count, bool IsOpen) : Piece;

/// <summary>A run of rows added by the overlay.</summary>
public sealed record InsertedPiece(IReadOnlyList<InsertedRow> Rows) : Piece;
