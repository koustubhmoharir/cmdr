namespace Csvedit.Core.Document;

/// <summary>Where the cursor of a view of the document is. Each undo step keeps one.</summary>
/// <param name="Row">The data row.</param>
/// <param name="Column">The column of the view: file columns, then formula columns.</param>
public readonly record struct CellPlace(int Row, int Column);
