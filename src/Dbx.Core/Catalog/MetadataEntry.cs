namespace Dbx.Core.Catalog;

/// <summary>
/// One piece of metadata of a database object, such as an extended property or a comment, shown under the key the database gives it.
/// </summary>
/// <param name="Key">The key, as stored; no key is treated specially.</param>
/// <param name="Value">The value, as text.</param>
public sealed record MetadataEntry(string Key, string Value);
