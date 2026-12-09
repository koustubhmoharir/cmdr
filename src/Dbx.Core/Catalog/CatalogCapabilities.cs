namespace Dbx.Core.Catalog;

/// <summary>What a catalog can give beyond names, columns, indexes and keys. The UI offers a feature only when its catalog has it.</summary>
[Flags]
public enum CatalogCapabilities
{
    /// <summary>The catalog gives none of the optional features.</summary>
    None = 0,

    /// <summary>The catalog gives object metadata (extended properties, comments).</summary>
    Metadata = 1,

    /// <summary>The catalog gives row estimates.</summary>
    RowEstimates = 2,

    /// <summary>The catalog gives view definitions.</summary>
    ViewDefinitions = 4,

    /// <summary>The catalog can search columns on the server.</summary>
    ColumnSearch = 8,
}
