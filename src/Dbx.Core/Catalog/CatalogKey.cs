namespace Dbx.Core.Catalog;

/// <summary>
/// A key or constraint of a table: a primary key, a unique constraint, a foreign key or a check. A field the catalog does not give
/// is null or empty.
/// </summary>
/// <param name="Name">The constraint's name.</param>
/// <param name="Kind">What the constraint is.</param>
/// <param name="Columns">The columns of the constraint, in order; empty when the catalog does not give them.</param>
/// <param name="Referenced">For a foreign key, the table it references; null when not given or not a foreign key.</param>
/// <param name="ReferencedColumns">For a foreign key, the referenced columns, in order.</param>
/// <param name="OnDelete">The delete action of a foreign key (for example <c>CASCADE</c>); null when not given.</param>
/// <param name="OnUpdate">The update action of a foreign key; null when not given.</param>
/// <param name="Definition">The expression of a check constraint; null when not given.</param>
/// <param name="Incoming">True when the constraint is a foreign key of another table that references this one.</param>
public sealed record CatalogKey(
    string Name,
    CatalogKeyKind Kind,
    IReadOnlyList<string> Columns,
    CatalogObjectRef? Referenced,
    IReadOnlyList<string> ReferencedColumns,
    string? OnDelete,
    string? OnUpdate,
    string? Definition,
    bool Incoming);
