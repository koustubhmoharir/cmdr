using Dbx.Core.Catalog;

namespace Dbx.Tui;

/// <summary>What the outline has of the listing of the database's objects.</summary>
internal enum ListingState
{
    /// <summary>Nothing has been asked yet.</summary>
    NotLoaded,

    /// <summary>The listing is being read.</summary>
    Loading,

    /// <summary>The listing is loaded.</summary>
    Loaded,

    /// <summary>The listing failed; the message says why.</summary>
    Failed,
}

/// <summary>What the outline has of one object's details.</summary>
internal enum DetailsState
{
    /// <summary>The details have not been asked for, or were dropped by a reset.</summary>
    NotLoaded,

    /// <summary>The details are being read.</summary>
    Loading,

    /// <summary>The details are loaded.</summary>
    Loaded,

    /// <summary>The database has no such object any more (dropped since the listing was read).</summary>
    Absent,

    /// <summary>The read failed; the message says why. Expanding the object again retries it.</summary>
    Failed,
}

/// <summary>A part of an expanded object: one of its tables, or its definition.</summary>
internal enum CatalogSection
{
    /// <summary>The columns: a table.</summary>
    Columns,

    /// <summary>The indexes: a table.</summary>
    Indexes,

    /// <summary>The keys and constraints: a table.</summary>
    Keys,

    /// <summary>The definition of a view or materialized view: its text lines.</summary>
    Definition,
}

/// <summary>
/// The details state of one object: its details when loaded, or the message when the read failed.
/// </summary>
/// <param name="State">The state.</param>
/// <param name="Details">The details; set only when <paramref name="State"/> is <see cref="DetailsState.Loaded"/>.</param>
/// <param name="Message">The reason of a failure; set only when <paramref name="State"/> is <see cref="DetailsState.Failed"/>.</param>
internal sealed record DetailsEntry(DetailsState State, CatalogDetails? Details = null, string? Message = null);
