namespace Shared.Core;

/// <summary>The column that <see cref="FolderSort"/> orders entries by.</summary>
public enum FolderSortColumn
{
    /// <summary>The name, compared with the current culture.</summary>
    Name,

    /// <summary>The size of a file. Entries without a size sort first in ascending order.</summary>
    Size,

    /// <summary>The modified time. Entries without a time sort first in ascending order.</summary>
    Modified,

    /// <summary>The extension, compared with the current culture.</summary>
    Type,
}
