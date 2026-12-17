using System.Globalization;
using System.Text;

namespace Shared.Core;

/// <summary>
/// The candidates of a find, taken from Everything's index when Everything is installed and running and the folder is on a volume that it
/// indexes. Otherwise the candidates are walked, as <see cref="FolderWalk"/> walks them, so the matches are the same either way, and only the
/// source of the candidates differs.
/// </summary>
/// <remarks>
/// <para>
/// Everything's search is looser than fuzzy matching: each word becomes a term whose letters are in order, with anything between them (see
/// <see cref="EverythingSearch"/>). So the index gives a superset, and the search scores each candidate and keeps the matches.
/// </para>
/// <para>
/// The index differs from the walk in two ways. A file that Everything has not indexed yet is not a candidate, and a file deleted a moment ago
/// may still be one, until the index catches up with the journal. Each candidate's folder flag comes from the index, so no candidate is looked
/// up on disk, which keeps a search over a large index quick. The index does not give the link flag, so a candidate's link flag is false until
/// the search reads the details of the results it keeps, which sets it (see <see cref="FolderListing.WithDetails"/>). A search is capped at
/// <see cref="MaxCandidates"/> candidates, and <see cref="SourceNote"/> says so when the index had more.
/// </para>
/// <para>
/// A cancelled search stops with an <see cref="OperationCanceledException"/>, and the walk is not used for it. Everything's query cannot be
/// stopped once it has started, but a search that is cancelled while it waits for its turn does not run its query at all.
/// </para>
/// <para>
/// One instance serves one search, since it keeps what that search did. It is not shared: <see cref="SourceNote"/> is read after the search.
/// </para>
/// </remarks>
public sealed class EverythingSource : IFileCandidateSource
{
    /// <summary>The most candidates a search takes from the index. More may match; the search's source note says so.</summary>
    public const int MaxCandidates = 100_000;

    // Candidates are checked for cancellation this often, so that a search over a large index can be stopped while it reads.
    private const int CancellationInterval = 256;

    private readonly IEverythingApi? _api;
    private readonly IFileCandidateSource _fallback;
    private volatile bool _usedEverything;
    private volatile bool _truncated;

    internal EverythingSource(IEverythingApi? api, IFileCandidateSource fallback)
    {
        _api = api;
        _fallback = fallback;
    }

    /// <summary>
    /// <c>via Everything</c> once the index has given the candidates, with <c>first 100,000 candidates</c> when it had more. Null when the walk
    /// gave them, which is also the case before the candidates are given.
    /// </summary>
    public string? SourceNote => !_usedEverything ? null
        : _truncated ? $"via Everything, first {MaxCandidates.ToString("N0", CultureInfo.InvariantCulture)} candidates"
        : "via Everything";

    /// <summary>
    /// Gives the entries below <paramref name="folder"/> that may match, from the index, or from the walk when the index cannot be used for
    /// this folder. Nothing is asked of Everything until the candidates are enumerated.
    /// </summary>
    public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(excludedFolders);

        return Enumerate(folder, query, excludedFolders, cancellation);
    }

    private IEnumerable<FolderEntry> Enumerate(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation)
    {
        _usedEverything = false;
        _truncated = false;
        cancellation.ThrowIfCancellationRequested();

        EverythingSearchResult? found = Search(folder, query, cancellation);
        if (found is null)
        {
            foreach (FolderEntry entry in _fallback.Candidates(folder, query, excludedFolders, cancellation))
            {
                yield return entry;
            }

            yield break;
        }

        _usedEverything = true;
        _truncated = found.Total > MaxCandidates;

        // The folder is the scope that an entry must be below, as a list that IsBelow takes.
        IReadOnlyList<string> scope = [folder];
        int seen = 0;
        foreach (EverythingItem item in found.Items)
        {
            if (++seen % CancellationInterval == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            if (EntryOf(item, scope, excludedFolders) is { } entry)
            {
                yield return entry;
            }
        }
    }

    // The index's answer for the query, or null when Everything cannot be used for the folder: it is not running, it did not answer, or it does
    // not index the folder's volume. An empty answer is first taken as the answer. Only then is the folder checked in the index: a folder that
    // has entries on disk but none in the index is on a volume that is not indexed, since such a volume gives nothing. An empty folder is not,
    // and the index's empty answer is right for it. The check is not made for a non-empty answer, which needs no check.
    private EverythingSearchResult? Search(string folder, FuzzyQuery query, CancellationToken cancellation)
    {
        IEverythingApi? api = _api;
        if (api is null)
        {
            return null;
        }

        try
        {
            EverythingSearchResult found = api.Search(EverythingSearch.Build(folder, query), MaxCandidates, cancellation);
            if (found.Total == 0 && IsNotIndexed(api, folder, cancellation))
            {
                return null;
            }

            return found;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Any failure means the index cannot be relied on for this search: a missing DLL, a call that Everything refuses, or a bad answer.
            // The walk gives the matches instead, so a find does not fail because of Everything. A cancelled search is not a failure, and is
            // left to propagate.
            return null;
        }
    }

    // Whether the folder is on a volume that the index does not cover: the folder has entries on disk, and the index has none for it.
    private static bool IsNotIndexed(IEverythingApi api, string folder, CancellationToken cancellation) =>
        api.Search(EverythingSearch.Folder(folder), 1, cancellation).Total == 0 && HasEntries(folder);

    // Whether the folder has an entry on disk. A folder that cannot be read is taken to have entries, so that the walk, which reports the
    // error, is used for it.
    private static bool HasEntries(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return true;
        }
    }

    // The entry for an index item, or null when it is not below the folder or is below an excluded folder. An excluded folder is itself an
    // entry, as the walk gives it, and only what is below it is left out. The entry comes from the item alone: the index is kept current by the
    // file system's journal, so the candidate is not looked up on disk, and a file that has just been deleted can still be listed here. Its
    // link flag is not known from the index, so it is false here; the details read for the results that are kept set it (see
    // FolderListing.WithDetails), and a missing file has no details.
    private static FolderEntry? EntryOf(EverythingItem item, IReadOnlyList<string> scope, IReadOnlyList<string> excludedFolders)
    {
        if (!ExcludedFolders.IsBelow(item.FullPath, scope) || ExcludedFolders.IsBelow(item.FullPath, excludedFolders))
        {
            return null;
        }

        string name = Path.GetFileName(item.FullPath);
        return name.Length == 0 ? null : new FolderEntry(name, item.FullPath, item.IsFolder, false, null, null);
    }
}

/// <summary>
/// Builds Everything search strings. Everything reads a search as terms separated by spaces, which must all match, and a term in double quotes
/// is one phrase. Each search is a folder term and one term for each word of the query.
/// </summary>
/// <remarks>
/// <para>
/// The folder term is the folder in double quotes with a trailing backslash, such as <c>"C:\proj\"</c>, which restricts the search to the folder
/// and everything below it.
/// </para>
/// <para>
/// A word's term is its characters joined by <c>**</c>, with <c>**</c> before and after, such as <c>"**a**b**c**"</c>. Everything matches a term
/// against the name, so the letters of a word are in one name, in order, with anything between them, as fuzzy matching allows. The term is in
/// double quotes so that the word's characters are not read as Everything's operators.
/// </para>
/// <para>
/// Some characters cannot be written in a term, since Everything reads them as wildcards (<c>*</c> and <c>?</c>), as the phrase's own quote
/// (<c>"</c>), or as syntax (<c>\</c>, <c>/</c>, <c>|</c>, <c>&lt;</c>, <c>&gt;</c> and <c>:</c>). They are left out of the term. Leaving a character
/// out of a term only widens the candidates, which the search then scores, so the matches do not change. A word with no character left is left
/// out of the search altogether for the same reason.
/// </para>
/// </remarks>
internal static class EverythingSearch
{
    private const string LeftOut = "\"*?\\/|<>:";

    /// <summary>The folder term, which restricts the search to the folder and everything below it.</summary>
    /// <param name="folder">A full path, such as <c>C:\proj</c>. A root such as <c>C:\</c> already ends with a backslash.</param>
    public static string Folder(string folder)
    {
        string scope = folder.EndsWith('\\') ? folder : folder + '\\';
        return "\"" + scope + "\"";
    }

    /// <summary>The whole search for the folder and the query: the folder term, then one term for each word that has a character to match.</summary>
    public static string Build(string folder, FuzzyQuery query)
    {
        var terms = new List<string> { Folder(folder) };
        foreach (FuzzyWord word in query.Words)
        {
            if (Term(word.Text) is { } term)
            {
                terms.Add(term);
            }
        }

        return string.Join(' ', terms);
    }

    /// <summary>The term for one word, such as <c>"**a**b**"</c>, or null when no character of the word can be written in a term.</summary>
    public static string? Term(string word)
    {
        var term = new StringBuilder();
        foreach (char letter in word)
        {
            if (LeftOut.IndexOf(letter) < 0)
            {
                term.Append("**").Append(letter);
            }
        }

        if (term.Length == 0)
        {
            return null;
        }

        return "\"" + term.Append("**") + "\"";
    }
}
