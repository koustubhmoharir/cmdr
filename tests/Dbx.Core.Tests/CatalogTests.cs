namespace Dbx.Core.Tests;

/// <summary>
/// The test classes that create and drop tables, views and routines in the test databases and read the catalogs. They run one after another:
/// on SQL Server a catalog read that runs alongside another class's DDL can block or be chosen as a deadlock victim.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CatalogTests
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "Catalog DDL";
}
