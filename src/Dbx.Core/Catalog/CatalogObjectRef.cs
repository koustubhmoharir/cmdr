namespace Dbx.Core.Catalog;

/// <summary>
/// The identity of a table or view: its schema and its name, exactly as the database spells them. Equality is ordinal, so two
/// objects whose names differ only in case are different objects.
/// </summary>
/// <param name="Schema">The schema's name; null when the provider has no schemas.</param>
/// <param name="Name">The object's name.</param>
public sealed record CatalogObjectRef(string? Schema, string Name);
