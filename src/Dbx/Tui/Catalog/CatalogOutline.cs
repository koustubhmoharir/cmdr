using Dbx.Core.Catalog;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>
/// The lines of the Tables and views tab, from its state: the listing, the filter, the details loaded for each object, and which
/// objects and sections are open. It has no views and no database. The view draws <see cref="Lines"/> and loads the details in
/// <see cref="WantedDetails"/>.
/// </summary>
/// <remarks>
/// The state changes only through its mutators, and each change that alters what is shown changes the state version. The lines are
/// cached by that version and the width, so a redraw with no change gives the same list. The visible objects (the listing with the
/// filter applied) are cached until the listing or the filter changes, so opening an object does not filter the listing again.
/// </remarks>
internal sealed partial class CatalogOutline
{
    /// <summary>The space between a name and the estimate or snippet after it.</summary>
    private const int Gap = 2;

    private static readonly IReadOnlySet<CatalogSection> NoSections = new HashSet<CatalogSection>();

    // The open objects in the order they were opened (the order of WantedDetails), and a set for the membership tests of every line.
    private readonly List<CatalogObjectRef> _expanded = new();
    private readonly HashSet<CatalogObjectRef> _expandedSet = new();

    // The open sections of each object. Kept when the object is closed, so opening it again shows the same sections.
    private readonly Dictionary<CatalogObjectRef, HashSet<CatalogSection>> _sections = new();
    private readonly Dictionary<CatalogObjectRef, DetailsEntry> _details = new();

    private ListingState _listingState = ListingState.NotLoaded;
    private CatalogListing? _listing;
    private string? _listingError;
    private string _filter = string.Empty;
    private IReadOnlyList<string> _words = [];

    private CatalogListing? _visibleOf;
    private string _visibleFilter = string.Empty;
    private IReadOnlyList<CatalogObject> _visible = [];

    private IReadOnlyDictionary<CatalogObjectRef, int> _visibleIndex = new Dictionary<CatalogObjectRef, int>();

    // The column search in effect: the matching columns of each object, or null when none is (the name filter then applies). Its capped flag
    // and whether a search runs are shown in the count.
    private IReadOnlyDictionary<CatalogObjectRef, IReadOnlyList<string>>? _columns;
    private bool _columnsCapped;
    private bool _columnsSearching;

    private long _version;
    private OutlineLayout? _layout;
    private long _layoutVersion = -1;
    private IReadOnlyList<OutlineLine>? _lines;
    private long _linesVersion = -1;
    private int _linesWidth = -1;

    // The number of object lines built so far. The tests read it to check that lines are built on access.
    internal int ObjectLinesBuilt { get; private set; }

    /// <summary>Creates an outline for a catalog with the given capabilities. It starts with the listing not loaded.</summary>
    /// <param name="capabilities">What the catalog gives beyond names, columns, indexes and keys.</param>
    public CatalogOutline(CatalogCapabilities capabilities)
    {
        Capabilities = capabilities;
    }

    /// <summary>What the catalog gives beyond names, columns, indexes and keys.</summary>
    public CatalogCapabilities Capabilities { get; }

    /// <summary>What the outline has of the listing.</summary>
    public ListingState ListingState => _listingState;

    /// <summary>The listing when it is loaded; null otherwise.</summary>
    public CatalogListing? Listing => _listing;

    /// <summary>The message of a failed listing; null otherwise.</summary>
    public string? ListingError => _listingError;

    /// <summary>The filter text, as given.</summary>
    public string FilterText => _filter;

    /// <summary>The objects of the listing that the filter shows. Zero while the listing is not loaded.</summary>
    public int VisibleCount => Visible().Count;

    /// <summary>The objects of the listing. Zero while the listing is not loaded.</summary>
    public int TotalCount => _listing?.Objects.Count ?? 0;

    /// <summary>
    /// The count for the filter row: <c>412</c> with no filter, <c>37 of 412</c> with one, grouped by spaces. Empty while the listing
    /// is not loaded.
    /// </summary>
    public string CountText
    {
        get
        {
            if (_listing is null)
            {
                return string.Empty;
            }

            if (_columnsSearching)
            {
                return "searching…";
            }

            if (_columns is not null)
            {
                // A capped search says how many of its matches are shown: the cap is the number of matches shown.
                return ResultsStatus.Group(VisibleCount) + " of " + ResultsStatus.Group(TotalCount)
                    + (_columnsCapped ? " (first " + ResultsStatus.Group(VisibleCount) + ")" : string.Empty);
            }

            return _words.Count == 0
                ? ResultsStatus.Group(TotalCount)
                : ResultsStatus.Group(VisibleCount) + " of " + ResultsStatus.Group(TotalCount);
        }
    }

    /// <summary>The note that the listing stopped at the object cap; null when the listing is complete or not loaded.</summary>
    public string? CappedText => _listing is { Capped: true }
        ? "only the first " + ResultsStatus.Group(CatalogLoader.DefaultObjectCap) + " objects were loaded"
        : null;

    /// <summary>
    /// The objects that are open and whose details are not loaded, in the order they were opened. The view loads them. An object
    /// whose details failed or were not found is not listed: it is asked for again only when it is opened again.
    /// </summary>
    public IReadOnlyList<CatalogObjectRef> WantedDetails =>
        _expanded.Where(obj => DetailsOf(obj).State == DetailsState.NotLoaded).ToList();

    /// <summary>The state of an object's details; not loaded when none were recorded.</summary>
    /// <param name="obj">The object.</param>
    public DetailsEntry DetailsOf(CatalogObjectRef obj) =>
        _details.TryGetValue(obj, out DetailsEntry? entry) ? entry : new DetailsEntry(DetailsState.NotLoaded);

    /// <summary>Whether an object is open.</summary>
    /// <param name="obj">The object.</param>
    public bool IsExpanded(CatalogObjectRef obj) => _expandedSet.Contains(obj);

    /// <summary>Whether a section of an object is open. It is shown only while the object is open.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="section">The section.</param>
    public bool IsSectionExpanded(CatalogObjectRef obj, CatalogSection section) =>
        (_sections.TryGetValue(obj, out HashSet<CatalogSection>? open) ? open : NoSections).Contains(section);

    /// <summary>
    /// The visible lines for a width, from the state. The list is virtual: its count is known at once, and each object's line is built
    /// when it is read. The same list is returned while the state and the width do not change.
    /// </summary>
    /// <param name="width">The width of the view in columns. Lines are not cut to it.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is negative.</exception>
    public IReadOnlyList<OutlineLine> Lines(int width)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);

        OutlineLayout layout = CurrentLayout();
        if (_lines is null || _linesVersion != _version || _linesWidth != width)
        {
            _lines = new OutlineLineList(layout, obj => ObjectLine(obj, width));
            _linesVersion = _version;
            _linesWidth = width;
        }

        return _lines;
    }

    /// <summary>
    /// The index of an object's line in the current lines, or -1 when the object is not visible (filtered out, or nothing is listed).
    /// The index does not depend on the width.
    /// </summary>
    /// <param name="obj">The object.</param>
    public int LineOf(CatalogObjectRef obj)
    {
        OutlineLayout layout = CurrentLayout();
        return layout.Single is null && layout.IndexOf.TryGetValue(obj, out int index) ? layout.LineOfObject(index) : -1;
    }

    /// <summary>The listing is being read: the outline shows loading until it is set.</summary>
    public void SetListingLoading()
    {
        _listingState = ListingState.Loading;
        _listing = null;
        _listingError = null;
        Changed();
    }

    /// <summary>The listing was read.</summary>
    /// <param name="listing">The listing.</param>
    /// <exception cref="ArgumentNullException"><paramref name="listing"/> is null.</exception>
    public void SetListing(CatalogListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        _listingState = ListingState.Loaded;
        _listing = listing;
        _listingError = null;
        Changed();
    }

    /// <summary>The listing could not be read.</summary>
    /// <param name="message">The reason, for the outline.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is null.</exception>
    public void SetListingFailed(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _listingState = ListingState.Failed;
        _listing = null;
        _listingError = message;
        Changed();
    }

    /// <summary>The details of an object are being read.</summary>
    /// <param name="obj">The object.</param>
    public void SetDetailsLoading(CatalogObjectRef obj)
    {
        _details[obj] = new DetailsEntry(DetailsState.Loading);
        Changed();
    }

    /// <summary>The details of an object were read.</summary>
    /// <param name="details">The details; the object is their <see cref="CatalogDetails.Ref"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="details"/> is null.</exception>
    public void SetDetails(CatalogDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);

        _details[details.Ref] = new DetailsEntry(DetailsState.Loaded, details);
        Changed();
    }

    /// <summary>The object is not in the database any more.</summary>
    /// <param name="obj">The object.</param>
    public void SetDetailsAbsent(CatalogObjectRef obj)
    {
        _details[obj] = new DetailsEntry(DetailsState.Absent);
        Changed();
    }

    /// <summary>The details of an object could not be read.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="message">The reason, for the outline.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is null.</exception>
    public void SetDetailsFailed(CatalogObjectRef obj, string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _details[obj] = new DetailsEntry(DetailsState.Failed, Message: message);
        Changed();
    }

    /// <summary>
    /// Sets the column search: while it is in effect, the visible objects are the listing's objects that have a match, in listing order, and the
    /// name filter does not apply. Each of them shows its matching columns in the line.
    /// </summary>
    /// <param name="matches">The matching objects; null when the column search is not in effect (every object shows, filtered by the name).</param>
    /// <param name="capped">True when the search stopped at its cap; the count then says so.</param>
    public void SetColumnSearch(IReadOnlyList<CatalogColumnMatch>? matches, bool capped = false)
    {
        _columns = matches?.ToDictionary(match => match.Ref, match => match.Columns);
        _columnsCapped = capped && matches is not null;
        _visibleOf = null;
        Changed();
    }

    /// <summary>Whether a column search runs: the count shows <c>searching…</c> while it does.</summary>
    /// <param name="searching">True while the search runs.</param>
    public void SetColumnSearching(bool searching)
    {
        if (_columnsSearching != searching)
        {
            _columnsSearching = searching;
            Changed();
        }
    }

    /// <summary>Sets the filter text. Its words must all match each object shown.</summary>
    /// <param name="text">The filter text; empty or white space shows every object.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public void SetFilter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text == _filter)
        {
            return;
        }

        _filter = text;
        _words = OutlineFilter.Words(text);
        Changed();
    }

    /// <summary>
    /// Opens an object and its default sections: Columns open, the others closed, the first time it is opened. An object whose details
    /// failed is set back to not loaded, so that its details are asked for again.
    /// </summary>
    /// <param name="obj">The object.</param>
    public void Expand(CatalogObjectRef obj)
    {
        bool changed = false;
        if (_expandedSet.Add(obj))
        {
            _expanded.Add(obj);
            SectionsOf(obj);
            changed = true;
        }

        if (DetailsOf(obj).State == DetailsState.Failed)
        {
            _details.Remove(obj);
            changed = true;
        }

        if (changed)
        {
            Changed();
        }
    }

    /// <summary>Closes an object. Its sections keep their state for the next time it is opened.</summary>
    /// <param name="obj">The object.</param>
    public void Collapse(CatalogObjectRef obj)
    {
        if (_expandedSet.Remove(obj))
        {
            _expanded.Remove(obj);
            Changed();
        }
    }

    /// <summary>Opens a section of an object. It shows only while the object is open.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="section">The section.</param>
    public void Expand(CatalogObjectRef obj, CatalogSection section)
    {
        if (SectionsOf(obj).Add(section))
        {
            Changed();
        }
    }

    /// <summary>Closes a section of an object: its rows are hidden.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="section">The section.</param>
    public void Collapse(CatalogObjectRef obj, CatalogSection section)
    {
        if (SectionsOf(obj).Remove(section))
        {
            Changed();
        }
    }

    /// <summary>Opens an object and all of its sections.</summary>
    /// <param name="obj">The object.</param>
    public void ExpandAll(CatalogObjectRef obj)
    {
        Expand(obj);

        HashSet<CatalogSection> sections = SectionsOf(obj);
        bool changed = false;
        foreach (CatalogSection section in Enum.GetValues<CatalogSection>())
        {
            changed |= sections.Add(section);
        }

        if (changed)
        {
            Changed();
        }
    }

    /// <summary>
    /// Alt+R: the listing is read again and the details are dropped, so that the open objects are asked for again. The open objects
    /// and their sections stay open.
    /// </summary>
    public void Reset()
    {
        _listingState = ListingState.Loading;
        _listing = null;
        _listingError = null;
        _details.Clear();
        Changed();
    }

    // The open sections of an object. The first time an object is looked at, Columns is open and the others are closed.
    private HashSet<CatalogSection> SectionsOf(CatalogObjectRef obj)
    {
        if (!_sections.TryGetValue(obj, out HashSet<CatalogSection>? open))
        {
            open = new HashSet<CatalogSection> { CatalogSection.Columns };
            _sections[obj] = open;
        }

        return open;
    }

    private void Changed() => _version++;

    // The listing with the filter applied, in listing order. Cached until the listing or the filter changes.
    private IReadOnlyList<CatalogObject> Visible()
    {
        if (_listing is null)
        {
            return [];
        }

        if (!ReferenceEquals(_visibleOf, _listing) || _visibleFilter != _filter)
        {
            // A column search, when it is in effect, replaces the name filter: its objects are the ones with a match.
            _visible = _columns is not null
                ? _listing.Objects.Where(obj => _columns.ContainsKey(obj.Ref)).ToList()
                : _words.Count == 0
                    ? _listing.Objects
                    : _listing.Objects.Where(obj => OutlineFilter.Matches(obj, _words)).ToList();

            // A new dictionary, not an update: a layout built earlier keeps the index it was built with.
            var index = new Dictionary<CatalogObjectRef, int>(_visible.Count);
            for (int i = 0; i < _visible.Count; i++)
            {
                index[_visible[i].Ref] = i;
            }

            _visibleIndex = index;
            _visibleOf = _listing;
            _visibleFilter = _filter;
        }

        return _visible;
    }

    // The layout of the lines for the current state version. Built only when the state changed since the last build.
    private OutlineLayout CurrentLayout()
    {
        if (_layout is null || _layoutVersion != _version)
        {
            _layout = BuildLayout();
            _layoutVersion = _version;
        }

        return _layout;
    }

    // The shape of the lines. A listing that is not loaded, or that shows nothing, is one status line. Otherwise the layout has the
    // visible objects, and the detail lines of the open ones: they are found through the visible index, not by walking every object.
    private OutlineLayout BuildLayout()
    {
        if (_listing is null)
        {
            return new OutlineLayout(_listingState == ListingState.Failed
                ? OutlineLines.Status(0, null, _listingError ?? "The listing failed.", OutlineRole.Error)
                : OutlineLines.Status(0, null, "loading…", OutlineRole.Message));
        }

        IReadOnlyList<CatalogObject> visible = Visible();
        if (visible.Count == 0)
        {
            string text = _listing.Objects.Count == 0 ? "no tables or views" : "no objects match the filter";
            return new OutlineLayout(OutlineLines.Status(0, null, text, OutlineRole.Message));
        }

        var open = new List<(int Index, IReadOnlyList<OutlineLine> Lines)>();
        foreach (CatalogObjectRef obj in _expanded)
        {
            if (_visibleIndex.TryGetValue(obj, out int index))
            {
                open.Add((index, DetailLines(visible[index])));
            }
        }

        open.Sort((left, right) => left.Index.CompareTo(right.Index));
        return new OutlineLayout(visible, _visibleIndex, open);
    }

    // The object's line: the fold glyph, the kind symbol and the name. The row estimate follows, right-aligned at the width, when it
    // fits with two spaces to spare. A filter that matched only the metadata shows its snippet there instead, cut to the space left.
    private OutlineLine ObjectLine(CatalogObject obj, int width)
    {
        ObjectLinesBuilt++;
        bool expanded = _expandedSet.Contains(obj.Ref);
        var spans = new List<OutlineSpan>
        {
            new(OutlineLines.Fold(expanded), OutlineRole.Fold),
            new(" ", OutlineRole.Dim),
            new(OutlineLines.KindSymbol(obj.Kind), OutlineRole.KindSymbol),
            new(" ", OutlineRole.Dim),
        };
        if (obj.Ref.Schema is { } schema)
        {
            spans.Add(new OutlineSpan(TextWidth.Clean(schema + "."), OutlineRole.Schema));
        }
        spans.Add(new OutlineSpan(TextWidth.Clean(obj.Ref.Name), OutlineRole.Name));
        int used = spans.Sum(span => TextWidth.Columns(span.Text));

        string? snippet = _columns is not null ? ColumnSnippet(obj) : _words.Count == 0 ? null : OutlineFilter.Snippet(obj, _words);
        if (snippet is not null)
        {
            int room = width - used - Gap;
            if (room > 0)
            {
                spans.Add(new OutlineSpan(new string(' ', Gap), OutlineRole.Dim));
                spans.Add(new OutlineSpan(TextWidth.Truncate(snippet, room), OutlineRole.Dim));
            }
        }
        else if (obj.RowEstimate is long rows)
        {
            string estimate = RowsText(rows);
            int pad = width - used - TextWidth.Columns(estimate);
            if (pad >= Gap)
            {
                spans.Add(new OutlineSpan(new string(' ', pad), OutlineRole.Dim));
                spans.Add(new OutlineSpan(estimate, OutlineRole.Dim));
            }
        }

        return new OutlineLine(OutlineLineKind.Object, 0, obj.Ref, null, true, expanded, spans, null);
    }

    // The snippet of an object with matching columns: its columns, in ordinal order, as the search found them. Null for an object with no match.
    private string? ColumnSnippet(CatalogObject obj) =>
        _columns is not null && _columns.TryGetValue(obj.Ref, out IReadOnlyList<string>? names)
            ? TextWidth.Clean("columns: " + string.Join(", ", names))
            : null;

    private static string RowsText(long rows) =>
        rows == 1 ? "~1 row" : "~" + ResultsStatus.Group(rows) + " rows";

    private List<OutlineLine> DetailLines(CatalogObject obj)
    {
        DetailsEntry entry = DetailsOf(obj.Ref);
        switch (entry.State)
        {
            case DetailsState.Loaded:
                return OutlineLines.Details(obj.Ref, obj.Kind, entry.Details!, SectionSetOf(obj.Ref));
            case DetailsState.Failed:
                return [OutlineLines.Status(1, obj.Ref, entry.Message ?? "The details could not be read.", OutlineRole.Error)];
            case DetailsState.Absent:
                return [OutlineLines.Status(1, obj.Ref, "not found (dropped?)", OutlineRole.Message)];
            default:
                return [OutlineLines.Status(1, obj.Ref, "loading…", OutlineRole.Message)];
        }
    }

    private IReadOnlySet<CatalogSection> SectionSetOf(CatalogObjectRef obj) =>
        _sections.TryGetValue(obj, out HashSet<CatalogSection>? open) ? open : NoSections;
}
